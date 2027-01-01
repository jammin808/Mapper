using System.Globalization;
using PlayMap.Core.Media;
using PlayMap.Core.Media.Optimise;
using PlayMap.Core.Model;
using PlayMap.Core.Playback;
using PlayMap.Engine.Host;
using PlayMap.Engine.Playback;
using PlayMap.Media;
using PlayMap.Media.Audio;
using PlayMap.Media.Ffmpeg;

namespace PlayMap.Engine.Show;

/// <summary>Sound on the air: the on-air playlist's item (the focused playlist, the one the clip verbs drive) plays through one
/// <see cref="AudioOut"/> slaved to the item's own anchor, so it follows GO, pause, seek, a rate (within the range sound plays;
/// beyond it the item is silent and <see cref="Problem"/> says why) and a panic's transport outcome as the picture does. Its gain
/// is the air's sound gain (master × panic, <see cref="EngineCore.AirAudioGain"/>) × the item's volume, computed as each service
/// step begins, and again as each block it read is handed over, at the leader instant of that moment (the output runs on the node's
/// own clock, which the network clock maps to the leader's), so PANIC and MASTER fade sound on the same show clock as picture. An
/// item that comes in over another sounds at the volume the switch will load it with, so the switch changes no level.
/// The lane decides what plays; a file is looked for and opened on a thread of its own and is handed over once open; the output's thread only reads.
/// <para>No call here waits for a file, and no lock is held over one: a share whose machine has gone may hold whatever asks it for a minute, or for
/// good. What such a file holds is a thread, the one that opens it, reads it or closes it, and an item elsewhere is opened and heard beside
/// it. No more than <see cref="MostFiles"/> are open, opening or closing at once, so no more threads than that are held: while that many do
/// not answer the next item is silent, and <see cref="Problem"/> says so. An old ask may wait on after the share has come back, or after the file came into
/// the node's store: an item whose file does not answer is asked for anew beside it, and the first to answer is heard.</para>
/// <para>Disposing it stops the sound and lets go of the output.</para></summary>
public sealed class AirAudio : IAsyncDisposable
{
    /// <summary>How many sound files may be open, opening or closing at once. A show whose files answer has two or three. One that waits for a share
    /// whose machine has gone gets an error for an answer within a minute or so, and eight is more items than a person tries in that time; each costs
    /// a thread and what its decoder holds.</summary>
    internal const int MostFiles = 8;

    private static readonly string NoRoom = string.Create(CultureInfo.InvariantCulture,
        $"the sound waits: {MostFiles} sound files before it have not answered; it is opened once one of them does: check the drive or network they are on");

    /// <summary>How long a file may take to open, or one read of it, before that is said to be why nothing is heard.</summary>
    private const long AnswersWithinNs = 2_000_000_000;

    /// <summary>How long after an item's file was asked for it is asked for anew, where it has not answered; after that one, twice as long.</summary>
    private const long AsksAgainAfterNs = 5_000_000_000;

    /// <summary>How many asks for one item's file may wait at once.</summary>
    private const int MostAsks = 3;

    /// <summary>An item is asked for anew by itself only while fewer files than this are held: the places above are for items a person goes to.</summary>
    private const int MostForAsks = MostFiles / 2;

    private readonly EngineCore _engine;
    private readonly Lock _gate = new(); // held for no file, ever
    private readonly List<SoundFile> _files = new(MostFiles); // every one that is not closed yet
    private (string PlaylistId, string ItemId, string MediaId)? _wanted;
    private (string PlaylistId, string ItemId, string MediaId)? _playing;
    private SoundFile? _file;
    private AirTimeline? _timeline;
    private (string PlaylistId, string ItemId, string MediaId)? _failed;
    private string _problem = "";
    private long _askedNs; // the instant a file was last asked for
    private long _wantedNs; // the instant the wanted item was last wanted anew
    private bool _disposed;

    internal AirAudio(EngineCore engine, AudioOut output)
    {
        _engine = engine;
        Output = output;
    }

    /// <summary>The output the air's sound plays through.</summary>
    public AudioOut Output { get; }

    /// <summary>The item playing now, or null.</summary>
    public string? ItemId
    {
        get
        {
            lock (_gate)
                return _playing?.ItemId;
        }
    }

    /// <summary>Why the wanted item has no sound ("" when it plays or nothing is wanted): its file cannot sound, or its anchor runs
    /// at a rate sound does not play (<see cref="AudioOut.Plays"/>), or its file stopped reading before its end
    /// (<see cref="FfmpegAudioDecoder.Problem"/>), or it does not answer.</summary>
    public string Problem
    {
        get
        {
            (string PlaylistId, string ItemId, string MediaId) playing;
            string read;
            lock (_gate)
            {
                if (_problem.Length > 0)
                    return _problem;
                var now = Output.Clock.NowNs;
                foreach (var asked in _files)
                {
                    // Once the item is heard, nothing of another ask for it is said of it.
                    if (_wanted != _playing && !asked.IsLeft && !asked.Opened && asked.Item == _wanted
                        && now - Math.Max(asked.SinceNs, _wantedNs) > AnswersWithinNs)
                        return DoesNotAnswer(asked);
                }
                if (_playing is not { } item)
                    return "";
                playing = item;
                read = _file?.Decoder?.Problem ?? "";
                if (read.Length == 0 && _file is { } file && Output.ReadingSinceNs is >= 0 and var since && now - since > AnswersWithinNs)
                    read = DoesNotAnswer(file);
            }
            var rate = AnchorOf(playing.PlaylistId, playing.ItemId).Rate;
            return AudioOut.Plays(rate)
                ? read
                : string.Create(CultureInfo.InvariantCulture,
                    $"sound plays at {AudioOut.MinRate:0.###}× to {AudioOut.MaxRate:0.###}×: the item runs at {rate:0.###}×, so it is silent");
        }
    }

    private static string DoesNotAnswer(SoundFile file) => $"{file.Media.Name}'s sound file does not answer: check the drive or network it is on";

    /// <summary>On the lane's tick: what should sound now, and the hand-over of a decoder that finished opening.</summary>
    internal void Follow(EngineSnapshot snap, long leaderNs)
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _timeline?.NoteVolume();
            var now = Output.Clock.NowNs;
            var wants = Wanted(snap, leaderNs);
            if (wants != _wanted)
                (_wanted, _wantedNs) = (wants, now);
            if (_failed is not null && _wanted != _failed)
            {
                _failed = null;
                _problem = "";
            }
            var (asks, oldest) = (0, long.MaxValue);
            SoundFile? silent = null;
            for (var i = _files.Count - 1; i >= 0; i--)
            {
                var file = _files[i];
                if (file is { IsLeft: false, Opened: true, Decoder: null })
                {
                    file.IsLeft = true;
                    silent = file.Item == _wanted ? file : silent;
                }
                if (file.IsLeft || file == _file)
                {
                    if (file.IsClosed)
                        _files.RemoveAt(i);
                }
                else if (file.Item != _wanted || _wanted == _playing)
                {
                    // It may never answer: nothing that comes after it waits for it.
                    LetGo(file);
                }
                else if (!file.Opened)
                {
                    (asks, oldest) = (asks + 1, Math.Min(oldest, file.SinceNs));
                }
                else if (file.Decoder is { } decoder)
                {
                    Hand(file, decoder);
                    return;
                }
            }
            // A file that cannot sound, and no other ask for it waits or has been heard: said here, on the tick that silences the item before it, so the
            // item and its problem move together.
            if (silent is not null && asks == 0 && _wanted != _playing)
                (_failed, _problem) = (silent.Item, silent.Problem);
            // Nothing wanted, nothing to say: a failure was the item's, and the item has left the air.
            if (_wanted is null)
                _problem = "";
            if (_wanted == _playing)
                return;
            if (_wanted is not { } wanted || wanted == _failed)
            {
                Silence();
                return;
            }
            // What is no longer wanted sounds on while the next one opens, but not over one that does not answer. An old ask that hangs says nothing of the
            // ones made since the item was wanted again.
            if (asks > 0 && now - Math.Max(oldest, _wantedNs) > AnswersWithinNs && _playing is not null)
                Silence();
            if (snap.Project.Project.FindMedia(wanted.MediaId) is not { } media)
                return;
            if (asks == 0)
                Begin(wanted, media, now);
            else if (asks < MostAsks && _files.Count < MostForAsks && now - _askedNs > AsksAgainAfterNs * asks)
                Ask(wanted, media, now);
        }
    }

    /// <summary>Begins to open an item's file, where there is room for one more.</summary>
    private void Begin((string PlaylistId, string ItemId, string MediaId) item, MediaItem media, long now)
    {
        // Wanted again while it is still being opened: that one will do while it is young, so going back and forth between two takes no more room than
        // the two. One that has not answered in time may never, and what answers now may be elsewhere: it is asked for anew beside it.
        var (asks, newest) = (0, long.MinValue);
        foreach (var file in _files)
        {
            if (file.Opened || file.Item != item || !ReferenceEquals(file.Media, media))
                continue;
            file.IsLeft = false;
            (asks, newest) = (asks + 1, Math.Max(newest, file.SinceNs));
        }
        _problem = "";
        if (asks > 0 && (now - newest <= AnswersWithinNs || asks >= MostAsks || _files.Count >= MostFiles))
            return;
        if (_files.Count >= MostFiles)
        {
            // What played has left the air; once it is closed there is room, unless none of them answers.
            Silence();
            _problem = NoRoom;
            return;
        }
        Ask(item, media, now);
    }

    private void Ask((string PlaylistId, string ItemId, string MediaId) item, MediaItem media, long now)
    {
        _askedNs = now;
        var file = new SoundFile(item, media, now);
        _files.Add(file);
        StartOpen(file);
    }

    /// <summary>Opens a file on a thread of its own. Its own method: the thread's closure (it captures the file) is made only
    /// when a decoder opens. Written in <see cref="Follow"/>, an optimised build would allocate that closure at the method's entry, on
    /// every tick of the show lane while sound is attached.</summary>
    private void StartOpen(SoundFile file) => file.Opens = OnItsOwn(() => Open(file));

    /// <summary>A file's opening or closing on a thread of its own: the pool has a few, and one that waits for a share that does not answer is gone from
    /// it for as long.</summary>
    private static Task OnItsOwn(Action work) => Task.Factory.StartNew(work, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    /// <summary>The file is done with: closed on a thread of its own once nobody reads it, or by the one that opens it. Nothing here waits for that.
    /// </summary>
    private static void LetGo(SoundFile file)
    {
        file.IsLeft = true;
        if (!file.Opened || file.Decoder is not { } decoder)
            return;
        decoder.Interrupt();
        _ = OnItsOwn(decoder.Dispose);
    }

    /// <summary>Where the item's sound is on this machine, as the picture finds its own and as a file of the show does: the node's store, a delivery
    /// package, the item's location (a relative one against the show's folder), then the version the picture plays, when that one has sound.</summary>
    private string PathOf(MediaItem media)
    {
        var node = _engine.Services.Media as MediaBackend;
        string? Kept(string hash) => !ContentHasher.IsValid(hash) ? null
            : _engine.Services.Media?.PathForHash(hash) ?? (node?.Packages.TryFind(hash, out var packaged) == true && File.Exists(packaged) ? packaged : null);
        if (Kept(media.ContentHash) is { } stored)
            return stored;
        var path = MediaLibrary.ResolvePath(media, _engine.ProjectFolderForFiles);
        if (File.Exists(path))
            return path;
        var formats = node?.Formats ?? BlockFormats.Bc1 | BlockFormats.Bc3 | BlockFormats.Bc4;
        var played = VersionChoice.Played(media, formats, h => Kept(h) is not null);
        return !ReferenceEquals(played, media) && played.Info.AudioChannels > 0 && Kept(played.ContentHash) is { } version ? version : path;
    }

    /// <summary>The focused playlist's item on the air at this instant — the incoming one from the instant it first shows, as the
    /// picture's fade brings it in — when its source is a media file with sound.</summary>
    private static (string, string, string)? Wanted(EngineSnapshot snap, long leaderNs)
    {
        if (snap.Playback.Focused is not { IsIdle: false } lane)
            return null;
        var (source, itemId) = lane.NextItemId is not null && leaderNs >= lane.NextShowsAtNs
            ? (lane.NextSource, lane.NextItemId)
            : (lane.Source, lane.ItemId);
        if (itemId is null || source.Kind != SourceKind.Media || snap.Project.Project.FindMedia(source.Id) is not { IsFile: true } media
            || media.Info.AudioChannels <= 0)
            return null;
        return (lane.PlaylistId, itemId, media.Id);
    }

    /// <summary>On a thread of its own: finds and opens the item's file and leaves it for the lane's next tick, or closes it where it was let go
    /// meanwhile.</summary>
    private void Open(SoundFile file)
    {
        FfmpegAudioDecoder? decoder = null;
        var problem = "";
        var name = file.Media.Name;
        try
        {
            var path = PathOf(file.Media);
            name = Path.GetFileName(path);
            decoder = new FfmpegAudioDecoder(path);
        }
        // Whatever stops a decoder from opening is this item's problem, said in STATE; the thread always reports back, so the sound
        // never stops following the show over one file.
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            problem = $"{name} has no sound this node can play: {ex.Message}";
        }
        bool left;
        lock (_gate)
        {
            (file.Decoder, file.Problem, file.Opened) = (decoder, problem, true);
            left = file.IsLeft;
        }
        if (left)
            decoder?.Dispose();
    }

    /// <summary>The opened file plays, slaved to its item's anchor; the one before is let go once the output holds the new one.</summary>
    private void Hand(SoundFile file, FfmpegAudioDecoder decoder)
    {
        // The first service step plays at the air's gain now, never at what the output last had (a panic or MASTER 0 while idle).
        var timeline = new AirTimeline(this, file.Item.PlaylistId, file.Item.ItemId);
        timeline.NoteVolume();
        // The one before, stopped first, cannot put its own volume in this one's place.
        Output.Stop();
        Output.Volume = timeline.GainAt(_engine.LeaderNowNs);
        Output.Play(decoder, timeline);
        _timeline = timeline;
        if (_file is not null)
            LetGo(_file);
        _file = file;
        _playing = file.Item;
        _problem = "";
    }

    private void Silence()
    {
        Output.Stop();
        _timeline = null;
        if (_file is not null)
            LetGo(_file);
        _file = null;
        _playing = null;
    }

    /// <summary>The item's anchor on the playlist as published now (held still once it is no longer the one on the air).</summary>
    private TimelineAnchor AnchorOf(string playlistId, string itemId)
    {
        if (!_engine.Snapshot.Playback.Playlists.TryGetValue(playlistId, out var lane))
            return TimelineAnchor.Zero;
        var clip = lane.ItemId == itemId ? lane.Clip : lane.NextItemId == itemId ? lane.NextClip : null;
        return clip?.Anchor ?? TimelineAnchor.Zero;
    }

    /// <summary>The item's timeline as the output's service step reads it, at the leader instant of each instant the step asks about: the
    /// anchor's position there, and the air's gain × the item's volume there, which the output applies before
    /// anything it hands over then.</summary>
    private sealed class AirTimeline(AirAudio owner, string playlistId, string itemId) : IAudioTimeline
    {
        private double _volume = 1;

        /// <summary>On the lane's tick: the volume the item is loaded with or, while it is still the next, will be at the switch. Read from the lane
        /// itself, for a next item's volume that is edited is published to nobody before the switch.</summary>
        public void NoteVolume()
        {
            if (owner._engine.Playback.Lane(playlistId) is not { } lane)
                return;
            if (lane.ItemId == itemId)
                Volatile.Write(ref _volume, lane.Volume);
            else if (lane.NextItemId == itemId)
                Volatile.Write(ref _volume, lane.NextItem?.Volume ?? lane.Volume);
        }

        /// <summary>The air's gain × the item's volume at a leader instant. The item on the air has its volume from the snapshot its anchor is
        /// from; one that is not has what the lane last had for it.</summary>
        public float GainAt(long leaderNs)
        {
            var volume = owner._engine.Snapshot.Playback.Playlists.TryGetValue(playlistId, out var lane) && lane.ItemId == itemId
                ? lane.Volume : Volatile.Read(ref _volume);
            return (float)(owner._engine.AirAudioGain(leaderNs) * Math.Clamp(volume, 0, 4));
        }

        public TimelinePosition At(long localNs)
        {
            var leaderNs = owner._engine.Services.Clock.ToLeader(localNs);
            owner.Output.Volume = GainAt(leaderNs);
            return AnchorTimeline.Position(owner.AnchorOf(playlistId, itemId), leaderNs);
        }
    }

    /// <summary>An item's sound file, from when it is asked for until it is closed. Read and written under the gate.</summary>
    internal sealed class SoundFile((string PlaylistId, string ItemId, string MediaId) item, MediaItem media, long sinceNs)
    {
        public (string PlaylistId, string ItemId, string MediaId) Item => item;

        public MediaItem Media => media;

        /// <summary>The instant it was asked for.</summary>
        public long SinceNs => sinceNs;

        /// <summary>The thread that opens it.</summary>
        public Task Opens { get; set; } = Task.CompletedTask;

        public bool Opened { get; set; }

        public FfmpegAudioDecoder? Decoder { get; set; }

        /// <summary>Why it has none.</summary>
        public string Problem { get; set; } = "";

        /// <summary>Nothing plays it or will.</summary>
        public bool IsLeft { get; set; }

        /// <summary>It holds no thread and no memory any more.</summary>
        public bool IsClosed => Opens.IsCompleted && (Decoder is null || Decoder.Closed.IsCompleted);

        /// <summary>Waits until it is closed, once it was let go.</summary>
        public async Task WhenClosed()
        {
            await Opens.ConfigureAwait(false);
            if (Decoder is { } decoder)
                await decoder.Closed.ConfigureAwait(false);
        }
    }

    /// <summary>How long the node's end waits for files to close, a read under way and its output's end among it: one that answers is closed by then. One that
    /// does not keeps its thread and its memory until it answers, or the process is gone. The supervisor gives the whole engine five seconds to end.</summary>
    internal TimeSpan ClosesWithin { get; set; } = TimeSpan.FromSeconds(1);

    public async ValueTask DisposeAsync()
    {
        List<Task> closing;
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            Silence();
            foreach (var file in _files)
            {
                if (!file.IsLeft)
                    LetGo(file);
            }
            closing = [.. _files.Select(f => f.WhenClosed())];
        }
        _engine.DetachAirAudio(this);
        // The one wait for all of it begins before the output's own.
        var given = Task.Delay(ClosesWithin);
        Output.Dispose();
        await Task.WhenAny(Task.WhenAll(closing), given).ConfigureAwait(false);
    }
}
