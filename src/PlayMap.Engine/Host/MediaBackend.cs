using System.Collections.Concurrent;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using PlayMap.Core.Bus;
using PlayMap.Core.Media;
using PlayMap.Core.Media.Decode;
using PlayMap.Core.Media.Hap;
using PlayMap.Core.Model;
using PlayMap.Engine.Optimise;
using PlayMap.Media;
using PlayMap.Media.Ffmpeg;
using PlayMap.Media.Hap;
using PlayMap.Media.Hw;
using PlayMap.Media.Packages;
using PlayMap.Media.Sources;
using PlayMap.Net;

using LibraryImport = PlayMap.Media.MediaImport;

namespace PlayMap.Engine.Host;

/// <summary>The media edge over PlayMap.Media: imports hash and probe a file (the hash remembered per path, size and
/// write time in the node's folder, so a clip is read once per machine); sources open through MediaSources; readiness
/// is checked in the background and answered from what the last check found, so STATE never waits on a disk or a
/// decoder. Beside it, the node's hash index: every verified file in the node's media store, the project's folder and
/// the library's own paths, by SHA-256 — what PathForHash answers, what the web port serves to peers (Net's
/// <see cref="IMediaStore"/>) and what a fetched file lands in. Without FFmpeg the node still imports (hash, size,
/// a kind from the name) and says why nothing decodes; it never stops for it.
/// <para>HAP plays on the GPU: an item whose codec is one of the HAP family opens a <see cref="HapVideoSource"/> when the
/// renderer samples its block family (<see cref="UseRenderer"/>), else FFmpeg's CPU decoder for the five codecs it reads (with
/// the words why), and its readiness says when this node cannot show it at all (HAP R and HAP HDR without BPTC). Every clip
/// decoder opened here is listed with its facts (<see cref="OpenDecoders"/>) until it is disposed.</para></summary>
public sealed class MediaBackend : IMediaBackend, IMediaStore, IAsyncDisposable
{
    public const string HashCacheFile = "hash-cache.json";

    /// <summary>What readiness says of an item whose first check is still running.</summary>
    public const string Checking = "checking";

    /// <summary>The words of a sequence whose folder changed and is not read yet: the rest of what is said of it is of the folder as it was.</summary>
    internal const string FolderChanged = "its folder changed since it was checked: it is read again once it has settled and nothing plays or moves on an output";

    /// <summary>How often the library's files are looked at again (present, changed) and the index revalidated.</summary>
    public static readonly TimeSpan SweepEvery = TimeSpan.FromSeconds(3);

    /// <summary>The sweep leaves the sequences' folders alone for this many times as long as looking at them all took it, by the shorter of
    /// the last two looks: a folder of thousands of pictures on a slow network drive has at most a fiftieth of the drive's time, and one look
    /// a sleeping drive held up does not put the next off by the hour.</summary>
    internal const int LookRest = 50;

    /// <summary>Files in the project folder the index hashes: pictures and sound, never a project or a sidecar.</summary>
    private static readonly HashSet<string> MediaExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mov", ".m4v", ".mkv", ".webm", ".avi", ".mxf", ".mpg", ".mpeg", ".ts", ".m2ts", ".wmv", ".flv", ".gif",
        ".png", ".jpg", ".jpeg", ".tif", ".tiff", ".exr", ".dpx", ".webp", ".bmp", ".tga", ".jxl", ".hdr",
        ".wav", ".mp3", ".aac", ".flac", ".ogg", ".m4a", ".aif", ".aiff", ".opus",
    };

    private const int FolderDepth = 3;

    private readonly NodeHome _home;
    private readonly ILogger _log;
    private readonly HashCache _cache;
    private readonly ContentHasher _hasher;
    private readonly ConcurrentDictionary<string, Check> _checks = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Indexed> _index = new(StringComparer.Ordinal);
    private readonly Channel<Func<CancellationToken, Task>> _work =
        Channel.CreateUnbounded<Func<CancellationToken, Task>>(new UnboundedChannelOptions { SingleReader = true });

    /// <summary>What each sequence was when it was last checked, by its item: known while its folder is away too, so a folder that comes back
    /// is told from one never read. Written by the worker.</summary>
    private readonly ConcurrentDictionary<string, LastCheck> _known = new(StringComparer.Ordinal);

    /// <summary>The pictures said to be unreadable, by the item they are of.</summary>
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, bool>> _unread = new(StringComparer.Ordinal);

    /// <summary>When the sweep may look at the sequences' folders again (the sweep's own).</summary>
    private long _nextLookNs = long.MinValue;
    private long? _lastLookNs;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _worker;
    private Task _sweeper = Task.CompletedTask;
    private volatile EngineCore? _engine;
    private volatile string? _indexedFolder;
    private int _reindexQueued;

    /// <summary>What the pass under way added to the index: the worker's own.</summary>
    private int _added;
    private int _saidFfmpeg;
    private volatile int _formats = (int)(BlockFormats.Bc1 | BlockFormats.Bc3 | BlockFormats.Bc4);
    private volatile bool _rendererSaid;
    private readonly Lock _openGate = new();
    private readonly List<OpenDecoder> _open = [];
    private volatile IGpuShare? _platformShare;
    private volatile ZeroCopyState _zeroCopy = ZeroCopyState.None;
    private volatile IUploadArena? _arena;

    public MediaBackend(NodeHome home, ILogger log)
        : this(home, log, new PackageStore((home ?? throw new ArgumentNullException(nameof(home))).Folder))
    {
    }

    internal MediaBackend(NodeHome home, ILogger log, PackageStore packages)
    {
        _home = home;
        Packages = packages;
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _cache = new HashCache(Path.Combine(home.Folder, HashCacheFile));
        _hasher = new ContentHasher(_cache);
        Directory.CreateDirectory(home.MediaStore);
        _worker = Task.Run(() => WorkAsync(_stop.Token), CancellationToken.None);
        Queue(ct =>
        {
            Packages.Load(ct);
            return Task.CompletedTask;
        });
        QueueReindex();
    }

    /// <summary>The delivery packages in this node's folder: read once at the start, on the worker, before any check. What they hold is found
    /// here by its hash; a sequence is no file that a peer can ask for (<see cref="PathForHash"/>).</summary>
    public PackageStore Packages { get; }

    /// <summary>A package that was just checked whole in this node's folder: what each output of it is is remembered, saved once, and its
    /// pictures are not read again to learn it.</summary>
    public async Task RememberAsync(StoredPackage package, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(package);
        var (manifest, identities, sizes) = (package.Manifest, package.Manifest.Identities(), package.Manifest.Sizes());
        for (var i = 0; i < identities.Length; i++)
        {
            var (output, identity) = (manifest.Outputs[i], identities[i]);
            var place = package.PlaceOf(output);
            // What was found there before, of pictures that are gone since, keeps nothing waiting.
            foreach (var old in _known.Where(k => k.Value.Path == place))
                _known.TryRemove(old);
            try
            {
                _hasher.Remember(place, identity, sizes[i]);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or MediaOpenException)
            {
                _log.LogWarning(ex, "{Output} of a package is read again when it is checked.", output.Folder);
            }
        }
        try
        {
            await _cache.SaveAsync(ct);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // It saves time alone: after a restart the pictures are read again to learn what they are.
            _log.LogWarning(ex, "What a package holds could not be saved.");
        }
    }

    /// <summary>Why a package was not taken in after all, without the path that a system's words may name: those go to this node's own log.</summary>
    internal string NotTaken(Exception why)
    {
        _log.LogWarning(why, "A package was not taken in.");
        return why is OutOfMemoryException ? "it is too large for this machine's memory" : "something went wrong, and this node's own log says what";
    }

    /// <summary>Items that were missing are looked at again by their next reader: what came may be what they name.</summary>
    public void LookAgain()
    {
        foreach (var (id, check) in _checks)
            if (check.Path is null)
                _checks.TryRemove(new KeyValuePair<string, Check>(id, check));
        Changed?.Invoke();
    }

    /// <summary>The sweep runs by itself every few seconds (a test that makes each sweep itself turns this off).</summary>
    internal bool SweepsItself { get; init; } = true;

    /// <summary>How a sequence's folder is looked at: its names, sizes and times, and no picture opened (a test counts the looks and says how
    /// long each takes).</summary>
    internal Func<string, PicturesStamp?> LookAt { get; init; } = PicturesStamp.Of;

    /// <summary>Whether the drive is the show's: a playlist plays, or something the node puts out moves. Asked on the sweep's thread, once a
    /// sweep at most, and on the worker's between two pictures: it reads the engine's snapshots alone, never a disk (a test starts a show in
    /// the middle of a reading here).</summary>
    internal Func<EngineCore, bool> Moves { get; init; } = OutputPicture.AnyMoves;

    /// <summary>A check finished, the index moved or a file came or went: STATE's media facts may have changed.</summary>
    public event Action? Changed;

    /// <summary>Words worth the journal (FFmpeg missing, a file that will not decode), said once each.</summary>
    public event Action<string>? Said;

    /// <summary>Files the index holds verified now.</summary>
    public int IndexedFiles => _index.Count;

    /// <summary>How often the hash cache was written to disk since the node started.</summary>
    public long HashCacheSaves => _cache.Saves;

    /// <summary>Starts reading the library from a running engine: its project's folder, its items and whether a show
    /// plays (the project folder is not hashed while one does — the disk is the show's).</summary>
    public void Attach(EngineCore engine)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        if (SweepsItself)
            _sweeper = Task.Run(() => SweepAsync(_stop.Token), CancellationToken.None);
        QueueReindex();
    }

    /// <summary>Whether the FFmpeg libraries load, and the words when they do not.</summary>
    public static bool FfmpegReady(out string words)
    {
        if (FfmpegLoader.TryLoad(out var problem))
        {
            words = "";
            return true;
        }
        words = FfmpegWords(problem);
        return false;
    }

    /// <summary>The loader's reason in the operator's words: what is missing and every folder searched.</summary>
    public static string FfmpegWords(string loaderProblem) =>
        loaderProblem.Contains("were not found", StringComparison.Ordinal)
            ? "FFmpeg 9 libraries not found: searched " + string.Join(", ", FfmpegLoader.CandidateFolders())
              + $" (and their lib and bin folders) — set {FfmpegLoader.EnvironmentVariable} to the folder that holds them"
            : "FFmpeg 9 libraries could not be used: " + loaderProblem;

    public async Task<MediaImport> ImportAsync(string location, IProgress<double>? progress, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(location);
        var relay = progress is null ? null : new ImportRelay(progress);
        var found = await MediaLibrary.ImportAsync(location, _hasher, relay, ct);
        if (found.Problem == MediaProblem.LibrariesMissing)
            SayFfmpeg(found.Message);
        else if (!found.Ok)
            Said?.Invoke($"{found.Name} imported, but it will not play here: {found.Message}");
        else if (found.Note.Length > 0)
            Said?.Invoke($"{found.Name} imported: {found.Note}");
        if (ContentHasher.IsValid(found.ContentHash) && File.Exists(found.Location))
            AddVerified(found.ContentHash, found.Location, Path.GetFileName(found.Location));
        Changed?.Invoke();
        return Adapt(found);
    }

    /// <summary>The engine's import facts from the library's (the problem rides in readiness and the journal).</summary>
    private static MediaImport Adapt(LibraryImport found) =>
        new(found.Kind, found.Info, found.ContentHash, found.SizeBytes, found.Name);

    public IVideoSource? Open(MediaItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Kind is MediaKind.Audio or MediaKind.Web or MediaKind.Embed)
            return null;   // no FFmpeg picture: audio is heard, pages and embeds are another renderer's
        // A capture: location is the capture grammar's alone, never an FFmpeg location; this node opens none yet.
        if (CaptureUri.Claims(item.Location))
            return null;
        // NDI, OMT, Spout: a handle on the engine's one warm receiver for the input (wp2-videoio), never FFmpeg.
        if (item.Kind == MediaKind.Stream && LiveUri.TryParse(item.Location, out var live, out _, out _) && live != LiveProtocol.Ffmpeg)
            return _engine?.VideoIo.Open(item);
        if (!FfmpegReady(out var words))
        {
            SayFfmpeg(words);
            return null;
        }
        // wp2-optimise: the file this node plays — the version VersionChoice picks (use: auto), the one named, or the source. Taken at
        // each open, so a change reaches the air at the item's next open and never under a decoder already open.
        item = Core.Media.Optimise.VersionChoice.Played(item, Formats, h => Lookup(h) is not null);
        var path = Resolve(item);
        if (path is null)
            return null;
        // Pictures that were refused as a sequence have no hash, and never reach the air; one with a hash was imported whole, by this node
        // or an older one, and is not asked again.
        if (item.Kind == MediaKind.ImageSequence && !ContentHasher.IsValid(item.ContentHash) && !MediaLibrary.MayOpenUnhashed(item, path, out var refusal))
        {
            _log.LogWarning("{Item} is not opened: {Words}", item.Name, refusal);
            return null;
        }
        try
        {
            var located = item with { Location = path };
            var why = "";
            if (item.Kind == MediaKind.Video && HapRoute(item, out why) is { } hap)
                return Track(item, new HapVideoSource(path, hap, item.Id), "");   // the arena is handed over in Track, under the gate
            var options = item.Kind == MediaKind.ImageSequence
                ? MediaSourceOptions.Default with { Sequence = ImageSequenceOptions.Default with { Unread = (picture, plays) => OnUnread(item, picture, plays) } }
                : MediaSourceOptions.Default;
            var choice = default(LadderChoice);
            if (item.Kind == MediaKind.Video)
            {
                (options, choice) = ClipOptions(item.Id);
            }
            var source = MediaSources.Open(located, null, options);
            if (source is FfmpegVideoSource clip)
            {
                clip.PathChanged += step => OnPathStep(item, step);
                return Track(item, clip, why, choice.Why, options.Video.Decoder.Gpu);
            }
            return source;
        }
        catch (Exception ex) when (ex is NotSupportedException or FfmpegUnavailableException or IOException or ArgumentException)
        {
            _log.LogWarning(ex, "{Item} would not open.", item.Name);
            return null;
        }
    }

    /// <summary>The renderer's device as wp2-output's platform shares it (the render host's start); the decode share of the context
    /// (<see cref="UseZeroCopy"/>) is preferred once the context has made one.</summary>
    public void UseGpu(IGpuShare? share) => _platformShare = share;

    /// <summary>What the render context offers decoders opened from now on: its share and whether zero-copy is ready, with the
    /// words why not (null when the context went). Open decoders keep their path.</summary>
    public void UseZeroCopy(IGpuShare? share, ZeroCopyPlatform? platform)
    {
        lock (_openGate)
        {
            var before = ZeroCopy.Share;
            _zeroCopy = platform is { } p ? new ZeroCopyState(share, p) : ZeroCopyState.None;
            if (!ReferenceEquals(before, ZeroCopy.Share))
            {
                // Open clips decoding onto the share that went: their surfaces do not import into the new context.
                foreach (var d in _open)
                    if (d.Source is FfmpegVideoSource { IsDisposed: false } clip)
                        clip.ShareChanged(share is null ? "the render context went" : "the render context was rebuilt");
            }
        }
        Changed?.Invoke();
    }

    /// <summary>The share and zero-copy facts decoders open with now.</summary>
    public (IGpuShare? Share, ZeroCopyPlatform Platform) ZeroCopy
    {
        get
        {
            var z = _zeroCopy;
            if (z.Share is not null)
                return (z.Share, z.Platform);
            var platform = _platformShare;
            return platform is null ? (null, ZeroCopyPlatform.None)
                : (platform, DecodeLadder.Platform(platform, platform.Api == GpuApi.D3D11 && platform.ZeroCopyWords.Length == 0,
                    platform.ZeroCopyWords.Length > 0 ? platform.ZeroCopyWords
                    : z.Platform.Words.Length > 0 ? z.Platform.Words : "the render context has not said what it imports yet"));
        }
    }

    /// <summary>The rung a clip opens on now, and its options: the policy (DECODE POLICY), the renderer's share and the proof.</summary>
    private (MediaSourceOptions Options, LadderChoice Choice) ClipOptions(string key)
    {
        var settings = _engine?.Services.Settings.Decode ?? DecodeSettings.Default;
        var (policy, forced) = _engine?.DecodeFacts.Policy ?? (DecodeLadder.TryParse(settings.Policy, out var p) ? p : DecodePolicy.Auto, false);
        var (share, platform) = ZeroCopy;
        var choice = DecodeLadder.Choose(policy, platform, forced);
        var zero = DecodeLadder.Rank(choice.Ceiling) is 1 or 2;
        // Opened again: it starts from the top of the ladder, whatever the renderer's share remembers of its last open.
        share?.Forget(key);
        var queueHw = Math.Clamp(settings.QueueFramesHw, 2, 32);
        var decoder = DecoderOptions.Default with
        {
            AllowHardware = choice.Ceiling != DecodePath.Software,
            HardwareDevice = settings.Device.Length > 0 ? settings.Device : null,
            Gpu = zero ? share : null,
            Ceiling = choice.Ceiling,
            QueueFramesHw = queueHw,
        };
        var video = VideoSourceOptions.Default with
        {
            Decoder = decoder,
            Queue = zero ? PlayMap.Media.Frames.QueueSettings.Default with { QueueFrames = queueHw } : PlayMap.Media.Frames.QueueSettings.Default,
        };
        return (MediaSourceOptions.Default with { Video = video }, choice);
    }

    /// <summary>A clip stepped down the ladder: one journal row, and STATE moves.</summary>
    internal void OnPathStep(MediaItem item, PathStep step)
    {
        var words = $"{item.Name}: {DecodeLadder.Word(step.From)} → {DecodeLadder.Word(step.To)} — {step.Why}";
        _log.LogWarning("{Words}", words);
        if (_engine is { } engine)
            engine.Journal.Add("decode", words, ok: false);
        Changed?.Invoke();
    }

    /// <summary>A picture of a sequence that cannot be read, in the journal's place for a decode fault: one row for the picture however
    /// often its turn comes and the sequence is opened again, until the sequence is checked again.</summary>
    private void OnUnread(MediaItem item, string picture, bool plays)
    {
        var said = _unread.GetOrAdd(item.Id, _ => new ConcurrentDictionary<string, bool>(StringComparer.Ordinal));
        if (!said.TryAdd(picture, true))
            return;
        var words = $"{item.Name}: {SequenceFrames.Shown(picture)} cannot be read — {(plays ? "the picture before it is held in its place" : "it is the first, and the sequence does not play")}";
        _log.LogWarning("{Words}", words);
        _engine?.Journal.Add("decode", words, ok: false);
        Changed?.Invoke();
    }

    /// <summary>The renderer's upload arena now (null when there is none).</summary>
    public IUploadArena? Arena => _arena;

    /// <summary>The renderer's block families and upload arena (None and null when its context goes: then the families every
    /// desktop GL has are assumed until it says again). HAP sources move to the arena (or off it: they return once none is writing
    /// into the old one). Readiness of HAP items is looked at again.</summary>
    public void UseRenderer(BlockFormats formats, IUploadArena? arena)
    {
        var known = formats != BlockFormats.None;
        _formats = (int)(known ? formats : BlockFormats.Bc1 | BlockFormats.Bc3 | BlockFormats.Bc4);
        _rendererSaid = known;
        lock (_openGate)
        {
            // Each source returns once none of its frames is being written into the old arena (a HAP frame's decompress at most).
            _arena = arena;
            foreach (var d in _open)
                if (d.Source is HapVideoSource { IsDisposed: false } staged)
                    staged.UseArena(arena);
        }
        if (known)
        {
            // A clip opened before the renderer said (or for a context that went) stops with the words why when its blocks
            // cannot be sampled here, rather than reaching the renderer as frames it would draw black.
            foreach (var d in OpenDecoders())
                if (d.Source is HapVideoSource hap)
                    hap.UseFormats(formats);
        }
        foreach (var (id, check) in _checks)
            if (check.Key.Contains("|hap", StringComparison.Ordinal))
                _checks.TryRemove(new KeyValuePair<string, Check>(id, check));
        Changed?.Invoke();
    }

    /// <summary>The block families HAP sources open for (the renderer's, once it has said).</summary>
    public BlockFormats Formats => (BlockFormats)_formats;

    /// <summary>True once a render context has told this backend what it samples.</summary>
    public bool RendererKnown => _rendererSaid;

    /// <summary>The clip decoders open now, oldest first, with the item each plays and why it is not on a better path.</summary>
    public IReadOnlyList<OpenDecoder> OpenDecoders()
    {
        lock (_openGate)
        {
            _open.RemoveAll(d => d.Source is FfmpegVideoSource { IsDisposed: true } or HapVideoSource { IsDisposed: true });
            return [.. _open];
        }
    }

    private IVideoSource Track(MediaItem item, IVideoSource source, string why, string ladder = "", IGpuShare? opened = null)
    {
        lock (_openGate)
        {
            _open.RemoveAll(d => d.Source is FfmpegVideoSource { IsDisposed: true } or HapVideoSource { IsDisposed: true });
            _open.Add(new OpenDecoder(item.Id, item.Name, item.Info.VideoCodec, source, why) { Ladder = ladder });
            // Under the same gate UseRenderer swaps the arena: a source is either listed before a swap (and told by it) or given
            // the arena that is current after it.
            if (source is HapVideoSource hap)
                hap.UseArena(_arena);
            // A clip opened on a share the renderer has since replaced steps down at its first frame.
            if (source is FfmpegVideoSource clip && opened is not null && !ReferenceEquals(ZeroCopy.Share, opened))
                clip.ShareChanged("the renderer's context changed while the clip opened");
        }
        return source;
    }

    // HAP options for an item this node plays on the GPU, or null with the words why FFmpeg decodes it instead (or "").
    private HapSourceOptions? HapRoute(MediaItem item, out string why)
    {
        why = "";
        var generic = string.Equals(item.Info.VideoCodec, "hap", StringComparison.Ordinal);
        if (!HapCodecs.TryFromName(item.Info.VideoCodec, out var codec) && !generic)
            return null;
        var settings = _engine?.Services.Settings.Decode ?? DecodeSettings.Default;
        var formats = Formats;
        var missing = generic ? "" : HapCodecs.Missing(codec, formats);
        var ffmpegCan = generic || HapCodecs.FfmpegDecodes(codec);
        if (ffmpegCan && (missing.Length > 0 || string.Equals(settings.Hap, "ffmpeg", StringComparison.OrdinalIgnoreCase)))
        {
            why = missing.Length > 0 ? HapVideoSource.NotOnThisGpu(codec, missing) : "decode.hap is ffmpeg: FFmpeg decodes HAP on the CPU";
            return null;
        }
        // HAP R and HAP HDR have no CPU decoder: the source opens and refuses with the words when the GPU lacks BPTC.
        return new HapSourceOptions
        {
            Formats = formats,
            QueueFrames = Math.Clamp(settings.HapQueueFrames, 2, 64),
            ReadAheadMs = Math.Clamp(settings.HapReadAheadMs, 1, 10_000),
            ReadAheadMb = Math.Clamp(settings.HapReadAheadMb, 1, 4096),
            Workers = Math.Max(0, settings.HapWorkers),
            // No loop of its own: a clip that ends holds its last frame, and a consumer that wraps its time seeks back.
            Color = item.Color,
            // The arena is handed over under the open gate (Track), never read here: a context going between this and Track
            // would otherwise leave the source writing into an unmapped buffer.
            Arena = null,
        };
    }

    /// <summary>The words that say this node cannot show a HAP item at all (HAP R or HAP HDR without BPTC), or null.</summary>
    public string? HapRefusal(MediaItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (!HapCodecs.TryFromName(item.Info.VideoCodec, out var codec) || HapCodecs.FfmpegDecodes(codec))
            return null;
        var missing = HapCodecs.Missing(codec, Formats);
        return missing.Length > 0 ? HapVideoSource.NotOnThisGpu(codec, missing) : null;
    }

    /// <summary>What the last check found for this item, or — the first time it is asked, or when the item changed — what
    /// a look at the disk says now ("checking"), with the full check queued. A sequence whose pictures are not here is ready all the same
    /// where a version of it plays: its pictures do not travel, and the version's bytes were verified as they landed.</summary>
    public MediaReadiness Readiness(MediaItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var found = Found(item);
        return !found.Present && SequenceHere.Is(item) && SequenceHere.Played(this, item) is { } v
            ? new MediaReadiness(true, true, true, false, $"{v.Id} plays: the pictures are not on this node") : found;
    }

    private MediaReadiness Found(MediaItem item)
    {
        if (CaptureUri.Claims(item.Location))
            return new MediaReadiness(false, false, false, false, EngineCore.CaptureSourcesNotYetWords);
        if (!item.IsFile)
            return new MediaReadiness(true, true, item.Kind == MediaKind.Stream, false, "a URL — read from the network when it plays");
        var key = Key(item);
        if (_checks.TryGetValue(item.Id, out var known) && known.Key == key)
            return known.Readiness;
        var path = Resolve(item);
        var interim = new MediaReadiness(path is not null, false, false, false, path is null ? Missing(item) : Checking);
        _checks[item.Id] = new Check(key, interim, path, null, Pending: true);
        Queue(ct => CheckAsync(item, key, null, ct));
        return interim;
    }

    public string? PathForHash(string contentHash) => Lookup(contentHash)?.Path;

    /// <summary>The verified file with this hash ("sha256:…" or the bare hex), or null. A file that moved, changed or
    /// went since it was indexed is dropped from the index, never served.</summary>
    public MediaFile? Lookup(string sha256)
    {
        var hex = Hex(sha256);
        if (hex.Length == 0 || !_index.TryGetValue(hex, out var entry))
            return null;
        if (!Still(entry.Path, entry.Stat))
        {
            _index.TryRemove(new KeyValuePair<string, Indexed>(hex, entry));
            return null;
        }
        return new MediaFile(hex, entry.Path, entry.Stat.Length, entry.Name);
    }

    public IReadOnlyList<MediaFile> Manifest() =>
        _index.Keys.Select(Lookup).OfType<MediaFile>().OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Where a fetched file with this hash lands: the node's media store, named by its hash and keeping the
    /// extension a person knows it by.</summary>
    public string StorePath(string sha256, string name)
    {
        var ext = Path.GetExtension(name);
        if (ext.Length is 0 or > 8 || ext.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '.'))
            ext = ".bin";
        return Path.Combine(_home.MediaStore, Hex(sha256) + ext.ToLowerInvariant());
    }

    /// <summary>A file whose bytes were checked against the hash (a verified pull, an import): indexed at once and
    /// its hash remembered for the path, so it is never read again to learn what it is.</summary>
    public void AddVerified(string sha256, string path, string name)
    {
        var hex = Hex(sha256);
        var full = Path.GetFullPath(path);
        if (hex.Length == 0 || Stat(full) is not { } stat)
            return;
        _index[hex] = new Indexed(full, stat, name);
        _cache.Put(full, stat.Length, stat.WrittenUtc, ContentHasher.Prefix + hex);
        Queue(ct => _cache.SaveAsync(ct));
        LookAgain();
    }

    private static string Key(MediaItem item) => item.Kind + "|" + item.ContentHash + "|" + item.Location + "|" + item.Info.VideoCodec;

    /// <summary>What is said of an item that is not on this machine: the package to import, where it came in one.</summary>
    private string Missing(MediaItem item) =>
        _engine?.Store.Project.PackageOf(item.Id) is not { } package ? "missing: " + item.Location
            : Packages.IsRead ? NotHere(package) : Checking;

    /// <summary>What is said of a package whose files are not in this node's folder.</summary>
    internal static string NotHere(MediaPackage package) => $"{package.Words} is not on this machine: import it here";

    /// <summary>The bytes this item names on this machine: the indexed file with its hash (verified bytes), the output of a package with it,
    /// else the item's own location when something is there; null when neither. A package's is answered without the disk.</summary>
    private string? Resolve(MediaItem item)
    {
        if (!item.IsFile)
            return item.Location;
        if (ContentHasher.IsValid(item.ContentHash) && Lookup(item.ContentHash) is { } indexed)
            return indexed.Path;
        if (ContentHasher.IsValid(item.ContentHash) && Packages.TryFind(item.ContentHash, out var packaged))
            return packaged;
        var full = MediaLibrary.ResolvePath(item, ProjectFolder());
        try
        {
            if (item.Kind == MediaKind.ImageSequence)
                return ImageSequence.Resolve(full).Count > 0
                    || (!ContentHasher.IsValid(item.ContentHash) && ImageSequence.FolderExists(full)) ? full : null;
            return File.Exists(full) ? Path.GetFullPath(full) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    private string? ProjectFolder() =>
        _engine?.ProjectPath is { } p ? Path.GetDirectoryName(Path.GetFullPath(p)) : null;

    /// <summary>Checks an item on the worker. A sequence that was checked before is not read whole again while the show has the drive
    /// (<see cref="Moves"/>), whatever brought it here: found as it was, what was found of it stands; found another, it says that its folder
    /// changed, and the sweep has it read once nothing moves. Nor is it read before two looks in a row have found the same other folder, moving
    /// or not: pictures that went come back one after another, and a check asked meanwhile finds some of them.</summary>
    /// <param name="settled">The other folder the sweep's looks found twice; null for a check a reader asked, which is the first to look.</param>
    private async Task CheckAsync(MediaItem item, string key, Seen? settled, CancellationToken ct)
    {
        // A package somebody deleted by hand is found here, the one place that asks the disk for it.
        if (Packages.TryFind(item.ContentHash, out var packaged) && !File.Exists(packaged) && !Directory.Exists(packaged))
            Packages.ForgetGone();
        var path = Resolve(item);
        MediaReadiness readiness;
        FileStat? stat = null;
        PicturesStamp? pictures = null;
        if (path is null)
        {
            readiness = new MediaReadiness(false, false, false, false, Missing(item));
        }
        else
        {
            stat = Stat(path);
            var unread = "";
            if (item.Kind == MediaKind.ImageSequence)
            {
                pictures = LookAt(path);
                if (_known.TryGetValue(item.Id, out var last) && last.Key == key)
                {
                    var same = pictures == last.Pictures && string.Equals(path, last.Path, StringComparison.Ordinal);
                    if (same && (last.Found.Verified || ShowHasTheDrive()))
                    {
                        Checked(item, new Check(key, last.Found, path, stat, Pending: false, pictures));
                        return;
                    }
                    if (!same)
                        _unread.TryRemove(item.Id, out _);
                    var seen = new Seen(pictures);
                    if (ShowHasTheDrive() || (ContentHasher.IsValid(item.ContentHash)
                        && ((!same && seen != settled) || !await ReadAgainAsync(path, pictures, w => unread = w, ct))))
                    {
                        Checked(item, new Check(key, last.Found with { Words = FolderChanged }, path, stat, Pending: false, last.Pictures, seen, last.Found,
                            Elsewhere: !string.Equals(path, last.Path, StringComparison.Ordinal)));
                        return;
                    }
                }
            }
            var found = unread.Length > 0 ? new PlayMap.Media.MediaReadiness(item.Id, true, false, false, false, unread)
                : await MediaLibrary.CheckAsync(item with { Location = path }, null, _hasher, null, 0, ct);
            var words = found.Problem.Length > 0 && found.Note.Length > 0 ? found.Problem + "; " + found.Note : found.Problem + found.Note;
            var refused = item.Kind == MediaKind.ImageSequence && !found.Decodable && !ContentHasher.IsValid(item.ContentHash);
            if (!found.Decodable && !refused && !FfmpegReady(out var ffmpeg))
            {
                words = ffmpeg;
                SayFfmpeg(ffmpeg);
            }
            var decodable = found.Decodable;
            var firstFrame = found.FirstFrameReady;
            if (HapRefusal(item) is { } refusal)
            {
                // The file decodes, but this node's GPU cannot sample its blocks and no CPU decoder exists for them.
                decodable = false;
                firstFrame = false;
                words = refusal;
            }
            readiness = new MediaReadiness(found.Present, found.HashVerified, decodable, firstFrame, words.Length == 0 ? "ready" : words);
            if (found.HashVerified && stat is not null)
                _index[Hex(item.ContentHash)] = new Indexed(path, stat.Value, Path.GetFileName(path));
        }
        Checked(item, new Check(key, readiness, path, stat, Pending: false, pictures));
    }

    /// <summary>What a check found is what is said of the item from here on, while the item is the one it was asked of.</summary>
    private void Checked(MediaItem item, Check check)
    {
        if (_checks.TryGetValue(item.Id, out var current) && current.Key == check.Key)
        {
            _checks[item.Id] = check;
            if (check is { Path: { } path, Pictures: { Pictures: > 0 } pictures, Found: null, Readiness.Present: true })
                _known[item.Id] = new LastCheck(check.Key, path, pictures, check.Readiness);
        }
        Changed?.Invoke();
    }

    private bool ShowHasTheDrive() => _engine is { } engine && Moves(engine);

    /// <summary>Reads the pictures of a sequence whose folder changed, their hash into the cache the check asks; a picture whose bytes cannot be
    /// had is <paramref name="unread"/>'s. False when it gave way to a show that started, asked between two pictures, or when the folder was
    /// another at the end than at the beginning.</summary>
    private async Task<bool> ReadAgainAsync(string path, PicturesStamp? pictures, Action<string> unread, CancellationToken ct)
    {
        using var give = CancellationTokenSource.CreateLinkedTokenSource(ct);
        try
        {
            await _hasher.HashSequenceAsync(path, ImageSequence.Resolve(path), new Told(read =>
            {
                if (read < 1 && ShowHasTheDrive())
                    give.Cancel();
            }), give.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return false;
        }
        catch (MediaOpenException ex)
        {
            unread(ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;   // The folder went, or cannot be listed: the next sweep sees which.
        }
        return PicturesStamp.Of(path) == pictures;
    }

    /// <summary>Every few seconds: a checked file that changed or went is checked again (a sequence whose folder has another picture, one more
    /// or one less too, seen by its listing at the pace <see cref="LookRest"/> sets and read once nothing moves), a missing one that appeared
    /// (a fetch landed, a drive came back) too; items no longer in the project are forgotten; the index drops what is
    /// gone and is rebuilt when the project's folder moved.</summary>
    private async Task SweepAsync(CancellationToken ct)
    {
        while (await Waits.DelayAsync(SweepEvery, ct))
        {
            try
            {
                Sweep();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // A sweep that faults (a file system that threw something new) is that sweep's; the next one runs.
                _log.LogWarning(ex, "The media sweep faulted.");
            }
        }
    }

    internal void Sweep()
    {
        if (_engine is not { } engine)
            return;
        var moved = false;
        var media = engine.Store.Project.Media;
        var ids = media.Select(m => m.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var id in _checks.Keys.Where(id => !ids.Contains(id)).ToList())
            moved |= _checks.TryRemove(id, out _);
        foreach (var id in _unread.Keys.Where(id => !ids.Contains(id)).ToList())
            _unread.TryRemove(id, out _);
        foreach (var id in _known.Keys.Where(id => !ids.Contains(id)).ToList())
            _known.TryRemove(id, out _);
        bool? moves = null;
        var began = engine.Services.Mono.NowNs;
        var look = began >= _nextLookNs;
        var looked = false;
        foreach (var item in media.Where(m => m.IsFile))
        {
            if (!_checks.TryGetValue(item.Id, out var check) || check.Pending || check.Key != Key(item))
                continue;
            var sequence = item.Kind == MediaKind.ImageSequence;
            var stale = check.Path is null ? Resolve(item) is not null
                : check.Stat is { } s ? !Still(check.Path, s) : sequence ? !PicturesStamp.IsThere(check.Path) : !File.Exists(check.Path);
            if (sequence && check.Path is not null && look && !stale)
            {
                looked = true;
                moved |= Look(item, check, () => moves ??= Moves(engine));
                continue;
            }
            if (stale)
            {
                // Forgotten: the next reader queues the full check and says "checking" until it is done.
                moved |= _checks.TryRemove(new KeyValuePair<string, Check>(item.Id, check));
            }
        }
        if (looked)
        {
            var now = engine.Services.Mono.NowNs;
            var took = now - began;
            _nextLookNs = now + Math.Min(took, _lastLookNs ?? took) * LookRest;
            _lastLookNs = took;
        }
        // Copied in one step: the workers and the pulls add files meanwhile.
        foreach (var (hex, entry) in _index.ToArray())
            if (!Still(entry.Path, entry.Stat))
                moved |= _index.TryRemove(new KeyValuePair<string, Indexed>(hex, entry));
        if (!string.Equals(ProjectFolder(), _indexedFolder, StringComparison.Ordinal))
            QueueReindex();
        if (moved)
            Changed?.Invoke();
    }

    /// <summary>Looks at a checked sequence's folder. Once two looks in a row have found the same other folder than the one checked (one
    /// still being copied into is not read whole at every sweep) the sequence is checked again; while anything the node puts out moves, which
    /// has the drive to itself, it says its folder changed and is read when nothing does. A folder with none of its pictures left is nothing to
    /// read: the item is missing, whatever moves. True when what is said of it changed.</summary>
    private bool Look(MediaItem item, Check check, Func<bool> moves)
    {
        var now = LookAt(check.Path!);
        if (now == check.Pictures && !check.Elsewhere)
        {
            // As it was checked: what the check found stands.
            return check.Seen is not null && _checks.TryUpdate(item.Id, check with { Seen = null, Found = null, Readiness = check.Found ?? check.Readiness }, check)
                && check.Found is not null;
        }
        if (check.Seen is not { } seen || seen.Pictures != now)
        {
            _checks.TryUpdate(item.Id, check with { Seen = new Seen(now) }, check);
            return false;
        }
        if (now is { Pictures: 0 })
            return _checks.TryRemove(new KeyValuePair<string, Check>(item.Id, check));
        var found = check.Found ?? check.Readiness;
        if (now is not null && found.Present && moves())
        {
            if (check.Found is not null || !_checks.TryUpdate(item.Id, check with { Found = found, Readiness = found with { Words = FolderChanged } }, check))
                return false;
            // What was said of its pictures was of the folder as it was.
            _unread.TryRemove(item.Id, out _);
            return true;
        }
        // Checked again on the worker at once: a reader that found no check would list the folder itself.
        if (!_checks.TryUpdate(item.Id, check with { Readiness = found with { Verified = false, Words = Checking }, Pending = true }, check))
            return false;
        Queue(ct => CheckAsync(item, check.Key, seen, ct));
        return true;
    }

    private void QueueReindex()
    {
        if (Interlocked.Exchange(ref _reindexQueued, 1) == 0)
            Queue(ReindexAsync);
    }

    /// <summary>Hashes (once per file, through the cache) what the node's store and the project's folder hold, but the pictures a
    /// sequence of the project names: the sequence has a hash of its own, and no node asks for one picture of it. The
    /// project's folder waits while a show plays; what is left is taken at the next sweep. The cache is written once a pass.</summary>
    private async Task ReindexAsync(CancellationToken ct)
    {
        Volatile.Write(ref _reindexQueued, 0);
        var folder = ProjectFolder();
        var misses = _cache.Misses;
        _added = 0;
        try
        {
            await IndexFolderAsync(_home.MediaStore, 0, [], ct);
            if (folder is not null)
            {
                if (_engine?.IsAnimating == true)
                    return;   // the folder stays un-indexed; the next sweep sees it has not been and asks again
                await IndexFolderAsync(folder, FolderDepth, SequencePictures(), ct);
            }
            _indexedFolder = folder;
        }
        finally
        {
            // What was hashed is kept also when the node stops half way: a clip of many gigabytes is not read twice for that.
            if (_cache.Misses != misses)
                await _cache.SaveAsync(CancellationToken.None);
            if (_added > 0)
                Changed?.Invoke();
        }
    }

    /// <summary>Every picture the open project's sequences are made of. An item whose location is no path is that item's fault, and the rest of
    /// the show's folder is indexed all the same.</summary>
    private HashSet<string> SequencePictures()
    {
        var pictures = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (var item in _engine?.Store.Project.Media ?? [])
        {
            try
            {
                if (item.IsFile && MediaLibrary.ResolvePath(item, ProjectFolder()) is { Length: > 0 } path && ImageSequence.IsSequenceLocation(path))
                    pictures.UnionWith(ImageSequence.Resolve(path));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                _log.LogDebug(ex, "The pictures of {Item} could not be listed for the media index.", item.Name);
            }
        }
        return pictures;
    }

    private async Task IndexFolderAsync(string folder, int depth, HashSet<string> leftOut, CancellationToken ct)
    {
        if (!Directory.Exists(folder))
            return;
        List<string> files;
        try
        {
            files = Directory.EnumerateFiles(folder, "*", new EnumerationOptions
            {
                RecurseSubdirectories = depth > 0,
                MaxRecursionDepth = depth,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
            }).Where(f => MediaExtensions.Contains(Path.GetExtension(f)) || string.Equals(Path.GetDirectoryName(f), _home.MediaStore, StringComparison.Ordinal)).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.LogDebug(ex, "The folder {Folder} could not be listed for the media index.", folder);
            return;
        }
        var known = _index.Values.Select(e => (e.Path, e.Stat)).ToHashSet();
        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            if (file.EndsWith(".part", StringComparison.Ordinal) || file.EndsWith(".map", StringComparison.Ordinal) || file.EndsWith(".new", StringComparison.Ordinal))
                continue;   // a pull in progress: indexed when it is verified, never before
            if (leftOut.Contains(file) || Stat(file) is not { } stat || known.Contains((file, stat)))
                continue;
            try
            {
                var hash = await _hasher.HashAsync(file, save: false, cancellationToken: ct);
                _index[Hex(hash)] = new Indexed(file, stat, Path.GetFileName(file));
                _added++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _log.LogDebug(ex, "{File} could not be hashed for the media index.", file);
            }
        }
    }

    private void Queue(Func<CancellationToken, Task> work) => _work.Writer.TryWrite(work);

    private async Task WorkAsync(CancellationToken ct)
    {
        try
        {
            await foreach (var work in _work.Reader.ReadAllAsync(ct))
            {
                try
                {
                    await work(ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    // One check that faults is that item's: logged, and the next reader of it asks again.
                    _log.LogWarning(ex, "A media check faulted.");
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Stopped with work still queued: the node is going.
        }
    }

    private void SayFfmpeg(string words)
    {
        if (Interlocked.Exchange(ref _saidFfmpeg, 1) == 0)
        {
            _log.LogWarning("{Words}", words);
            Said?.Invoke(words);
        }
    }

    /// <summary>The bare lowercase hex of a "sha256:…" (or bare) hash; "" when it is not one.</summary>
    internal static string Hex(string? hash)
    {
        var h = (hash ?? "").Trim().ToLowerInvariant();
        if (h.StartsWith(ContentHasher.Prefix, StringComparison.Ordinal))
            h = h[ContentHasher.Prefix.Length..];
        return h.Length == 64 && h.All(Uri.IsHexDigit) ? h : "";
    }

    private static FileStat? Stat(string path)
    {
        try
        {
            var fi = ContentHasher.Followed(path);
            return fi.Exists ? new FileStat(fi.Length, fi.LastWriteTimeUtc) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    private static bool Still(string path, FileStat stat) => Stat(path) == stat;

    public async ValueTask DisposeAsync()
    {
        _work.Writer.TryComplete();
        await _stop.CancelAsync();
        try
        {
            await Task.WhenAll(_worker, _sweeper);
        }
        catch (OperationCanceledException)
        {
            // The loops end on the stop they were given.
        }
        _stop.Dispose();
        _cache.Dispose();
    }

    private readonly record struct FileStat(long Length, DateTime WrittenUtc);

    /// <summary>A clip decoder this backend opened: the item it plays, its codec, the source, and why it is not on a better path.</summary>
    public sealed record OpenDecoder(string ItemId, string Name, string Codec, IVideoSource Source, string Why)
    {
        /// <summary>Why the clip opened below the ladder's top (DecodeLadder.Choose's words: the policy, the renderer's share).</summary>
        public string Ladder { get; init; } = "";
    }

    /// <param name="Pictures">A sequence's folder as it was just before the pictures were read.</param>
    /// <param name="Seen">What the last look found, when that is not what was checked.</param>
    /// <param name="Found">What the check found, while <paramref name="Readiness"/> says that the folder changed since.</param>
    /// <param name="Elsewhere">The pictures that were checked lay in another place than <paramref name="Path"/>: names, sizes and times alike
    /// are then no proof that these are the pictures that were read.</param>
    private sealed record Check(string Key, MediaReadiness Readiness, string? Path, FileStat? Stat, bool Pending,
        PicturesStamp? Pictures = null, Seen? Seen = null, MediaReadiness? Found = null, bool Elsewhere = false);

    /// <summary>A sequence as it was last checked: where its pictures were, what its folder looked like and what was found.</summary>
    private sealed record LastCheck(string Key, string Path, PicturesStamp Pictures, MediaReadiness Found);

    /// <summary>One look at a sequence's folder; its pictures are null when the folder could not be listed.</summary>
    private sealed record Seen(PicturesStamp? Pictures);

    private sealed record ZeroCopyState(IGpuShare? Share, ZeroCopyPlatform Platform)
    {
        public static readonly ZeroCopyState None = new(null, ZeroCopyPlatform.None);
    }

    private sealed record Indexed(string Path, FileStat Stat, string Name);

    /// <summary>Told how far a reading is, on the reader's own thread.</summary>
    private sealed class Told(Action<double> tell) : IProgress<double>
    {
        public void Report(double value) => tell(value);
    }

    private sealed class ImportRelay(IProgress<double> to) : IProgress<ImportProgress>
    {
        // The hash is the long part of an import: its fraction is the import's.
        public void Report(ImportProgress value) => to.Report(value.Stage == "hash" ? value.Fraction : value.Stage == "done" ? 1 : 0);
    }
}
