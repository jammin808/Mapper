using System.Collections.Immutable;
using PlayMap.Core.Media;
using PlayMap.Core.Model;
using PlayMap.Core.Time;
using PlayMap.Media.Ffmpeg;
using PlayMap.Media.Sources;

namespace PlayMap.Media;

/// <summary>Where an import is: "probe", then "hash" (with the fraction of the bytes read), then "done".</summary>
public readonly record struct ImportProgress(string Stage, double Fraction);

/// <summary>What importing a path found: enough to make the library item, and the problem in words when the
/// file cannot be played here. <see cref="Note"/> is what is worth saying of an import that plays (the pictures a sequence lacks).</summary>
public sealed record MediaImport(
    string Location,
    string Name,
    MediaKind Kind,
    MediaInfo Info,
    string ContentHash,
    long SizeBytes,
    bool Decodable,
    MediaProblem Problem,
    string Message)
{
    public string Note { get; init; } = "";

    public bool Ok => Problem == MediaProblem.None;

    /// <summary>The library item for this import.</summary>
    public MediaItem ToItem(string id, ImmutableArray<string> tags = default) =>
        new(id, Name, Kind, Location, ContentHash, SizeBytes, Info, tags.IsDefault ? [] : tags);
}

/// <summary>A node's readiness for one item (Show Bus §7): the file is here, its bytes are the hash the
/// project names, a decoder made a picture of it, and the first frame is ready (a loaded source has the cue
/// frame decoded; without one, the probe decoded the first frame). <see cref="Problem"/> names the first thing
/// missing; <see cref="Note"/> what is wrong with a sequence that plays all the same (numbers left out; two runs in a folder an older
/// project names).</summary>
public sealed record MediaReadiness(string ItemId, bool Present, bool HashVerified, bool Decodable, bool FirstFrameReady, string Problem)
{
    public string Note { get; init; } = "";

    public bool Ready => Present && HashVerified && Decodable && FirstFrameReady;
}

/// <summary>The library's file work without the engine: import a path (kind, facts, hash, with progress) and
/// report an item's readiness. An image sequence's hash covers its frames in order (each frame's name and
/// hash), so the same sequence in another folder is the same media.</summary>
public static class MediaLibrary
{
    /// <summary>What is said of a refused import whose pictures are one whole sequence by now.</summary>
    public const string WholeNow = "it was refused when it was imported; its pictures are whole now — import it again";

    /// <summary>Whether an item is an image sequence whose import was refused: it has neither a hash nor one fact of a picture, which no
    /// import that was taken leaves. It stays refused whatever its folder holds later: a new import is the way back, for only that hashes
    /// the pictures and knows their count and rate.</summary>
    public static bool WasRefused(MediaItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.Kind == MediaKind.ImageSequence && !ContentHasher.IsValid(item.ContentHash) && item.Info == MediaInfo.Unknown;
    }

    /// <summary>Whether a sequence with no hash, whose pictures are at <paramref name="path"/> here, may be opened: never one whose import was
    /// refused, one whose pictures are not one sequence, nor one with Patterns' list or its unfinished mark beside it, whose import would have
    /// hashed it had the set been whole. The list is not read here; the words are the check's to say.</summary>
    public static bool MayOpenUnhashed(MediaItem item, string path, out string why)
    {
        why = WasRefused(item) ? "it was refused when it was imported — import it again"
            : ImageSequence.Read(path) is { Refused: true } read ? read.Problem
            : PatternsSet.Beside(path) ? "it was not imported whole" : "";
        return why.Length == 0;
    }

    /// <summary>The rate Patterns' list beside a sequence's pictures gives them; null without a list that is used, or for a set that is not
    /// whole. Reads the disk.</summary>
    public static FrameRate? RateBeside(string location) =>
        PatternsSet.Beside(location) && PatternsSet.Read(location, SequenceFolder.Look(location).Sizes) is { Problem.Length: 0 } set ? set.Rate : null;

    /// <summary>Probes and hashes a path. A file that cannot be played still imports (its problem says why); a
    /// path that is not there throws <see cref="FileNotFoundException"/>. A folder or a pattern whose pictures are not one sequence, or
    /// that Patterns' own list beside them says are not all there, or one of which cannot be read, is refused: it answers an image sequence
    /// with no hash and no facts, and the words why. So is one whose pictures are others at the end than at the beginning: what is judged,
    /// counted and hashed is one look at the folder. Patterns' list gives the pictures' rate; without one the facts hold none.</summary>
    public static async Task<MediaImport> ImportAsync(string path, ContentHasher hasher, IProgress<ImportProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(hasher);
        var full = Path.GetFullPath(path);
        if (ImageSequence.IsSequenceLocation(full))
            return await ImportSequenceAsync(full, hasher, progress, cancellationToken).ConfigureAwait(false);
        if (!File.Exists(full))
            throw new FileNotFoundException("no such file", full);
        progress?.Report(new ImportProgress("probe", 0));
        var probe = await MediaProbe.ProbeAsync(full, cancellationToken).ConfigureAwait(false);
        progress?.Report(new ImportProgress("probe", 1));
        var hash = await hasher.HashAsync(full, Hashing(progress), cancellationToken).ConfigureAwait(false);
        var size = ContentHasher.Followed(full).Length;
        progress?.Report(new ImportProgress("done", 1));
        return new MediaImport(full, NameOf(full, false), probe.Kind, probe.Info, hash, size, probe.Decodable, probe.Problem, probe.Message);
    }

    private static async Task<MediaImport> ImportSequenceAsync(string full, ContentHasher hasher, IProgress<ImportProgress>? progress, CancellationToken cancellationToken)
    {
        MediaImport Refused(string why) =>
            new(full, NameOf(full, true), MediaKind.ImageSequence, MediaInfo.Unknown, "", 0, false, MediaProblem.CannotOpen, why);
        // A long folder and its list are read on the compute threads, never on the caller's.
        var (folder, set) = await Core.Threading.Compute.RunAsync(() =>
        {
            var look = SequenceFolder.Look(full);
            return (look, look.Reading.Refused ? default : PatternsSet.Read(full, look.Sizes));
        }, cancellationToken).ConfigureAwait(false);
        if (folder.Reading.Refused)
            return Refused(folder.Reading.Problem);
        if (set.Problem.Length > 0)
            return Refused(set.Problem);
        progress?.Report(new ImportProgress("probe", 0));
        var probe = await MediaProbe.ProbePicturesAsync([.. folder.Pictures.Select(p => p.Path)], set.Rate, cancellationToken).ConfigureAwait(false);
        progress?.Report(new ImportProgress("probe", 1));
        var (hash, size) = ("", 0L);
        var unread = "";
        try
        {
            (hash, size) = await hasher.HashSequenceAsync(full, folder.Pictures, Hashing(progress), cancellationToken).ConfigureAwait(false);
        }
        catch (MediaOpenException ex)
        {
            unread = ex.Message + " — copy it again, then import it again";
        }
        // A folder still being copied is the usual reason for either, and says more than the picture that was met first.
        if (folder.Moved(SequenceFolder.Look(full)) is { Length: > 0 } moved)
            return Refused(moved);
        if (unread.Length > 0)
            return Refused(unread);
        progress?.Report(new ImportProgress("done", 1));
        var gap = folder.Reading.Gap;
        return new MediaImport(full, NameOf(full, true), probe.Kind, probe.Info, hash, size, probe.Decodable, probe.Problem, probe.Message)
        {
            Note = gap.Length > 0 && set.Note.Length > 0 ? gap + "; " + set.Note : gap + set.Note,
        };
    }

    private static Relay? Hashing(IProgress<ImportProgress>? progress) =>
        progress is null ? null : new Relay(f => progress.Report(new ImportProgress("hash", f)));

    /// <summary>An item's path on this machine: absolute as given, or relative to the project folder.</summary>
    public static string ResolvePath(MediaItem item, string? projectFolder)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (Path.IsPathRooted(item.Location) || string.IsNullOrEmpty(projectFolder))
            return item.Location;
        return Path.GetFullPath(Path.Combine(projectFolder, item.Location));
    }

    /// <summary>Checks an item's readiness. The hash is verified through the hasher (its cache spares a re-read
    /// of an unchanged file). With a loaded source, "first frame ready" is that source's preroll at
    /// <paramref name="cueNs"/>.</summary>
    public static async Task<MediaReadiness> CheckAsync(MediaItem item, string? projectFolder, ContentHasher hasher,
        IVideoSource? loaded = null, long cueNs = 0, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(hasher);
        if (!item.IsFile)
        {
            // Pages, embeds and streams have no bytes to verify; only a loaded source can say it has a picture.
            var live = loaded?.IsReadyAt(cueNs) ?? false;
            return new MediaReadiness(item.Id, true, true, true, live, live ? "" : "not loaded");
        }
        var path = ResolvePath(item, projectFolder);
        var hashed = ContentHasher.IsValid(item.ContentHash);
        var folder = item.Kind == MediaKind.ImageSequence ? SequenceFolder.Look(path) : null;
        // Pictures that are no one sequence were refused at import, which left the item with no hash. One an older project hashed plays on
        // in the order it had, and says what is wrong.
        if (folder is not null && !hashed && ImageSequence.FolderExists(path))
        {
            var refusal = folder.Reading.Refused ? folder.Reading.Problem : PatternsSet.Read(path, folder.Sizes).Problem;
            if (refusal.Length == 0 && WasRefused(item))
                refusal = folder.Unread is { } picture ? picture.Words + " — copy it again, then import it again" : WholeNow;
            if (refusal.Length > 0)
                return new MediaReadiness(item.Id, true, false, false, false, refusal);
        }
        var present = folder is not null ? folder.Pictures.Length > 0 : File.Exists(path);
        if (!present)
            return new MediaReadiness(item.Id, false, false, false, false, "missing: " + path);
        var note = folder is null ? "" : folder.Reading.Refused ? folder.Reading.Problem : folder.Reading.Gap;

        bool verified;
        string problem = "";
        if (!hashed)
        {
            verified = false;
            problem = "not hashed";
        }
        else
        {
            string hash;
            try
            {
                hash = folder is not null
                    ? (await hasher.HashSequenceAsync(path, folder.Pictures, null, cancellationToken).ConfigureAwait(false)).Hash
                    : await hasher.HashAsync(path, null, cancellationToken).ConfigureAwait(false);
            }
            catch (MediaOpenException ex)
            {
                return new MediaReadiness(item.Id, true, false, false, false, ex.Message);
            }
            verified = string.Equals(hash, item.ContentHash, StringComparison.Ordinal);
            if (!verified)
                problem = "the file's bytes are not the ones the project names";
        }

        var probe = await (folder is not null ? MediaProbe.ProbePicturesAsync([.. folder.Pictures.Select(p => p.Path)], null, cancellationToken)
            : MediaProbe.ProbeAsync(path, cancellationToken)).ConfigureAwait(false);
        if (!probe.Decodable && problem.Length == 0)
            problem = probe.Message;
        var firstFrame = loaded is not null ? loaded.IsReadyAt(cueNs) : probe.Decodable && item.Kind != MediaKind.Audio;
        if (item.Kind == MediaKind.Audio)
            firstFrame = probe.Decodable;
        if (!firstFrame && problem.Length == 0)
            problem = "first frame not decoded yet";
        return new MediaReadiness(item.Id, true, verified, probe.Decodable, firstFrame, problem) { Note = note };
    }

    private static string NameOf(string full, bool sequence)
    {
        if (!sequence)
            return Path.GetFileNameWithoutExtension(full);
        if (Directory.Exists(full))
            return Path.GetFileName(Path.TrimEndingDirectorySeparator(full));
        var name = Path.GetFileNameWithoutExtension(full);
        var cut = name.IndexOfAny(['%', '#']);
        var stem = (cut > 0 ? name[..cut] : name).TrimEnd('_', '-', '.', ' ');
        return stem.Length > 0 ? stem : Path.GetFileName(Path.GetDirectoryName(full)) ?? name;
    }

    private sealed class Relay(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}

/// <summary>Options for <see cref="MediaSources.Open"/>.</summary>
public sealed record MediaSourceOptions
{
    public VideoSourceOptions Video { get; init; } = VideoSourceOptions.Default;
    public ImageSequenceOptions Sequence { get; init; } = ImageSequenceOptions.Default;

    /// <summary>The rate a sequence plays at when its item does not say (its MediaInfo.FrameRate).</summary>
    public FrameRate SequenceRate { get; init; } = MediaProbe.DefaultSequenceRate;

    public static readonly MediaSourceOptions Default = new();
}

/// <summary>Opens the picture source for a library item: a clip, a still, a sequence (at the item's frame rate),
/// or a network stream (read as a live source, newest frame wins). Audio, pages and embeds have no FFmpeg
/// picture source.</summary>
public static class MediaSources
{
    public static IVideoSource Open(MediaItem item, string? projectFolder = null, MediaSourceOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(item);
        options ??= MediaSourceOptions.Default;
        var path = MediaLibrary.ResolvePath(item, projectFolder);
        return item.Kind switch
        {
            MediaKind.Video => new FfmpegVideoSource(path, options.Video, item.Id),
            MediaKind.Image => new ImageSource(path, item.Id),
            MediaKind.ImageSequence => new ImageSequenceSource(path,
                FrameRate.TryParse(item.Info.FrameRate, out var rate) && rate.IsValid ? rate : options.SequenceRate, options.Sequence, item.Id),
            MediaKind.Stream => new CaptureSource(new CaptureOptions { Format = "", Device = item.Location }, item.Id),
            _ => throw new NotSupportedException($"a {item.Kind} item has no picture source here"),
        };
    }
}
