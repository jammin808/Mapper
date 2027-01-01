using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using PlayMap.Core.Model;
using PlayMap.Core.Time;
using PlayMap.Engine.Show;
using PlayMap.Engine.Tests.Host;
using PlayMap.Media.Audio;
using PlayMap.Tests;

namespace PlayMap.Engine.Tests.Show;

/// <summary>Sound files on a share that stops answering: as such a file is looked for, as it is read, and as its item leaves the air. The show lane goes
/// on, every line and STATE is answered, and the next item is heard. What holds is a test's own gate, share or pipe, and every step has a limit, so a
/// lane that waits for a file fails here and does not hang.</summary>
[Collection("render host")]
public sealed class FrozenAirSoundTests
{
    private const int Samples = AudioOut.BlockFrames * FfmpegAudioDecoder.Channels;

    /// <summary>Far longer than any line needs that waits for no file.</summary>
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    private static string Hash(int n) => "sha256:" + n.ToString("x64", CultureInfo.InvariantCulture);

    /// <summary>A show of tones, each item a file of its own in the node's store, of a length the show states.</summary>
    private static Project Show(int items, int seconds = 4)
    {
        FfmpegFactAttribute.UseDefaultLibraries();
        var tone = MediaInfo.Unknown with { DurationNs = seconds * 1_000_000_000L, AudioCodec = "pcm_s16le", AudioChannels = 2, AudioRate = 48_000 };
        var numbers = Enumerable.Range(0, items).ToArray();
        return ShowRig.OneScreen() with
        {
            Media = [.. numbers.Select(n => new MediaItem($"md_{n}", $"Tone {n}", MediaKind.Audio, $"/nowhere/{n}.wav", Hash(n), 0, tone, []))],
            Playlists =
            [
                new Playlist("pl_show", "Show", [.. numbers.Select(n => PlaylistItem.For($"it_{n}", SourceRef.Media($"md_{n}"), $"Tone {n}"))], false, null),
            ],
        };
    }

    /// <summary>A store on a share: a file that is held is not found, nor said to be missing, until it is let go; or only the first asks for it wait so, and
    /// those after them are answered, as once the share is back. Those that waited may be told of another place than these.</summary>
    private sealed class Share : IMediaBackend, IDisposable
    {
        private readonly Lock _gate = new();
        private readonly Dictionary<string, (string Path, ManualResetEventSlim LetGo, int Waits, string Late)> _files = [];
        private readonly List<string> _asked = [];

        public Share Has(int n, string path, bool held = false, int waits = int.MaxValue, string? late = null)
        {
            _files.Add(Hash(n), (path, new ManualResetEventSlim(!held), waits, late ?? path));
            return this;
        }

        /// <summary>The files asked for, in order.</summary>
        public string[] Asked
        {
            get
            {
                lock (_gate)
                    return [.. _asked];
            }
        }

        public int Waiting { get; private set; }

        public void LetGo(int n) => _files[Hash(n)].LetGo.Set();

        public void LetGo()
        {
            foreach (var (_, letGo, _, _) in _files.Values)
                letGo.Set();
        }

        public string? PathForHash(string contentHash)
        {
            if (!_files.TryGetValue(contentHash, out var file))
                return null;
            lock (_gate)
            {
                _asked.Add(contentHash);
                if (_asked.Count(h => h == contentHash) > file.Waits)
                    return file.Path;
                Waiting++;
            }
            file.LetGo.Wait();
            lock (_gate)
                Waiting--;
            return file.Late;
        }

        public Task<MediaImport> ImportAsync(string location, IProgress<double>? progress, CancellationToken ct) =>
            throw new NotSupportedException("this test imports nothing");

        public Core.Media.IVideoSource? Open(MediaItem item) => null;

        public MediaReadiness Readiness(MediaItem item) => new(true, true, true, true, "ready");

        public void Dispose()
        {
            LetGo();
            foreach (var (_, letGo, _, _) in _files.Values)
                letGo.Dispose();
        }
    }

    /// <summary>The sound ends as it does with its node.</summary>
    private static async Task End(AirAudio sound) => await Task.Run(async () => await sound.DisposeAsync()).WaitAsync(Limit);

    private static async Task Go(ShowRig rig, int n)
    {
        await rig.Ok($"PLAYLIST GO pl_show it_{n}").WaitAsync(Limit);
        // A tick is known by the clock it saw.
        rig.Advance(1);
        await rig.Ticked().WaitAsync(Limit);
    }

    /// <summary>What STATE says of the sound, asked as a desk asks.</summary>
    private static async Task<(string? Item, string Problem)> Said(ShowRig rig)
    {
        // STATE is written anew for each fiftieth of a second while an item plays.
        rig.Advance(20);
        await rig.Ticked().WaitAsync(Limit);
        var sound = (await Task.Run(rig.Show).WaitAsync(Limit)).GetProperty("sound");
        return (sound.GetProperty("item").GetString(), sound.GetProperty("problem").GetString()!);
    }

    /// <summary>The item plays. Asked on a thread of its own, for the sound answers nobody while a lane that holds it waits for a file.</summary>
    private static async Task Plays(AirAudio sound, string item) =>
        Assert.Equal("", await Task.Run(async () => await ShowRig.Eventually(() => sound.ItemId == item) ? "" : $"{item} does not play: {sound.Problem}")
            .WaitAsync(Limit + Limit));

    /// <summary>The level of the sound a fifth of a second from now.</summary>
    private static async Task<double> Level(ShowRig rig, AirAudio sound)
    {
        var block = new float[Samples];
        for (var i = 0; i < 20; i++)
        {
            rig.Advance(10);
            await Task.Run(() => sound.Output.Render(block)).WaitAsync(Limit);
        }
        return Math.Sqrt(block.Sum(x => x * (double)x) / block.Length);
    }

    [Fact]
    public async Task AFileThatIsNotFoundNorMissingHoldsNeitherALineNorTheNextItem()
    {
        using var share = new Share().Has(0, AirAudioTests.Tone.Value, held: true).Has(1, AirAudioTests.Tone.Value);
        await using var rig = new ShowRig(Show(2), s => s with { Media = share });
        var sound = rig.Engine.StartAirAudio(AudioOut.OpenLoopback(rig.Clock));
        try
        {
            await Go(rig, 0);
            Assert.True(await ShowRig.Eventually(() => share.Waiting == 1), "the file was not looked for");
            Assert.Equal((null, ""), await Said(rig));
            rig.Advance(2_100);
            await rig.Ticked().WaitAsync(Limit);
            Assert.Equal((null, "Tone 0's sound file does not answer: check the drive or network it is on"), await Said(rig));

            await Go(rig, 1);
            await Plays(sound, "it_1");
            Assert.Equal(("it_1", ""), await Said(rig));
            Assert.InRange(await Level(rig, sound), 0.35, 0.36);

            // Found at last, with its item long off the air: nothing of it is heard.
            share.LetGo(0);
            Assert.True(await ShowRig.Eventually(() => share.Waiting == 0), "the file was let go");
            await rig.Ticked();
            Assert.Equal(("it_1", ""), await Said(rig));
            Assert.InRange(await Level(rig, sound), 0.35, 0.36);
            Assert.Equal([Hash(0), Hash(1)], share.Asked);
        }
        finally
        {
            share.LetGo();
            await End(sound);
        }
    }

    /// <summary>The first ask may wait on long after the share is back, or the file came into the store by another way: a person who goes back to the item,
    /// or waits, has it asked for anew.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnItemIsHeardOnceItsFileAnswersThoughTheFirstAskNeverDoes(bool goesBack)
    {
        using var share = new Share().Has(0, AirAudioTests.Tone.Value, held: true, waits: 1).Has(1, AirAudioTests.Tone.Value);
        await using var rig = new ShowRig(Show(2, seconds: 600), s => s with { Media = share });
        var sound = rig.Engine.StartAirAudio(AudioOut.OpenLoopback(rig.Clock));
        try
        {
            await Go(rig, 0);
            Assert.True(await ShowRig.Eventually(() => share.Waiting == 1), "the file was not looked for");
            rig.Advance(2_100);
            if (goesBack)
            {
                await Go(rig, 1);
                await Plays(sound, "it_1");
                await Go(rig, 0);
            }
            else
            {
                await rig.Ticked().WaitAsync(Limit);
                Assert.Equal([Hash(0)], share.Asked);
                rig.Advance(3_000);
                await rig.Ticked().WaitAsync(Limit);
            }
            await Plays(sound, "it_0");
            Assert.Equal(("it_0", ""), await Said(rig));
            Assert.Equal(1, share.Waiting);
            // The one that was late is closed when it comes, and nothing of it is heard.
            share.LetGo(0);
            Assert.True(await ShowRig.Eventually(() => share.Waiting == 0), "the file was let go");
            await rig.Ticked().WaitAsync(Limit);
            Assert.Equal(("it_0", ""), await Said(rig));
        }
        finally
        {
            share.LetGo();
            await End(sound);
        }
    }

    /// <summary>An item that is asked for again and again takes three of the eight places and no more, and none of those kept for others.</summary>
    [Fact]
    public async Task AnItemThatNeverAnswersIsAskedForThreeTimesAtMost()
    {
        using var share = new Share().Has(0, AirAudioTests.Tone.Value, held: true).Has(1, AirAudioTests.Tone.Value, held: true).Has(2, AirAudioTests.Tone.Value);
        await using var rig = new ShowRig(Show(3, seconds: 600), s => s with { Media = share });
        var sound = rig.Engine.StartAirAudio(AudioOut.OpenLoopback(rig.Clock));
        async Task Waits(int seconds)
        {
            for (var i = 0; i < seconds; i++)
            {
                rig.Advance(1_000);
                await rig.Ticked().WaitAsync(Limit);
            }
        }
        try
        {
            await Go(rig, 0);
            await Waits(60);
            Assert.True(await ShowRig.Eventually(() => share.Waiting == 3), $"{share.Waiting} asks wait");
            Assert.Equal((null, "Tone 0's sound file does not answer: check the drive or network it is on"), await Said(rig));
            await Go(rig, 1);
            await Waits(60);
            Assert.True(await ShowRig.Eventually(() => share.Waiting == 4), $"{share.Waiting} asks wait");
            // Going back to it takes no more either.
            await Go(rig, 0);
            await Waits(5);
            Assert.Equal(4, share.Asked.Length);
            await Go(rig, 2);
            await Plays(sound, "it_2");
        }
        finally
        {
            share.LetGo();
            await End(sound);
        }
    }

    /// <summary>A file that fails beside an ask that waits says nothing yet: the other may be heard. The last one's reason stands.</summary>
    [Fact]
    public async Task TheReasonIsSaidOnceNoAskIsLeft()
    {
        using var share = new Share().Has(0, "/nowhere/gone.wav", held: true, waits: 1);
        await using var rig = new ShowRig(Show(1, seconds: 600), s => s with { Media = share });
        var sound = rig.Engine.StartAirAudio(AudioOut.OpenLoopback(rig.Clock));
        try
        {
            await Go(rig, 0);
            Assert.True(await ShowRig.Eventually(() => share.Waiting == 1), "the file was not looked for");
            rig.Advance(5_100);
            await rig.Ticked().WaitAsync(Limit);
            Assert.True(await ShowRig.Eventually(() => share.Asked.Length == 2), "it was not asked for anew");
            for (var i = 0; i < 5; i++)
                Assert.Equal((null, "Tone 0's sound file does not answer: check the drive or network it is on"), await Said(rig));
            // One that fails at once is asked for no oftener than one that waits.
            Assert.Equal(2, share.Asked.Length);
            rig.Advance(5_100);
            await rig.Ticked().WaitAsync(Limit);
            Assert.True(await ShowRig.Eventually(() => share.Asked.Length == 3), "it was not asked for anew");
            share.LetGo(0);
            Assert.True(await ShowRig.Eventually(() => sound.Problem.StartsWith("gone.wav has no sound this node can play: ", StringComparison.Ordinal)), sound.Problem);
            var asked = share.Asked.Length;
            rig.Advance(30_000);
            await rig.Ticked().WaitAsync(Limit);
            Assert.Equal(asked, share.Asked.Length);
        }
        finally
        {
            share.LetGo();
            await End(sound);
        }
    }

    /// <summary>The first ask fails as the second's file plays already, before the lane has let go of it: the item is heard, and nothing is said against
    /// it. The ticks are the test's own, so that it is between two of them.</summary>
    [Fact]
    public async Task AnAskThatFailsOnceTheItemIsHeardSaysNothing()
    {
        using var share = new Share().Has(0, AirAudioTests.Tone.Value, held: true, waits: 1, late: "/nowhere/gone.wav");
        await using var rig = new ShowRig(Show(1, seconds: 600), s => s with { Media = share });
        var sound = new AirAudio(rig.Engine, AudioOut.OpenLoopback(rig.Clock));
        void Tick() => sound.Follow(rig.Engine.Snapshot, rig.Engine.LeaderNowNs);
        try
        {
            await Go(rig, 0);
            Tick();
            Assert.True(await ShowRig.Eventually(() => share.Waiting == 1), "the file was not looked for");
            rig.Advance(5_100);
            await rig.Ticked().WaitAsync(Limit);
            Tick();
            Assert.True(await ShowRig.Eventually(() =>
            {
                if (sound.ItemId is null)
                    Tick();
                return sound.ItemId == "it_0";
            }), sound.Problem);
            share.LetGo(0);
            Assert.True(await ShowRig.Eventually(() => share.Waiting == 0), "the file was let go");
            // It fails as soon as it is looked for where nothing is.
            await Task.Delay(200);
            for (var i = 0; i < 5; i++)
            {
                rig.Advance(1_000);
                await rig.Ticked().WaitAsync(Limit);
                Tick();
                Assert.Equal(("it_0", ""), (sound.ItemId, sound.Problem));
            }
            await rig.Ok("VIDEO SEEK 1s ON pl_show").WaitAsync(Limit);
            Assert.InRange(await Level(rig, sound), 0.35, 0.36);
        }
        finally
        {
            share.LetGo();
            await End(sound);
        }
    }

    /// <summary>The first ask still hangs as the second's file plays: what is said on that very tick.</summary>
    [Fact]
    public async Task AnAskThatHangsOnceTheItemIsHeardSaysNothing()
    {
        using var share = new Share().Has(0, AirAudioTests.Tone.Value, held: true, waits: 1);
        await using var rig = new ShowRig(Show(1, seconds: 600), s => s with { Media = share });
        var sound = new AirAudio(rig.Engine, AudioOut.OpenLoopback(rig.Clock));
        void Tick() => sound.Follow(rig.Engine.Snapshot, rig.Engine.LeaderNowNs);
        try
        {
            await Go(rig, 0);
            Tick();
            Assert.True(await ShowRig.Eventually(() => share.Waiting == 1), "the file was not looked for");
            rig.Advance(5_100);
            await rig.Ticked().WaitAsync(Limit);
            Tick();
            Assert.True(await ShowRig.Eventually(() =>
            {
                if (sound.ItemId is null)
                    Tick();
                return sound.ItemId == "it_0";
            }), sound.Problem);
            var said = sound.Problem;
            Tick();
            Assert.Equal(("", ""), (said, sound.Problem));
        }
        finally
        {
            share.LetGo();
            await End(sound);
        }
    }

    /// <summary>An ask that was left waiting is taken back when its item is wanted again, but its age is not the item's: the two seconds are counted from
    /// when the item was wanted anew, for what sounds and for what is said alike.</summary>
    [Fact]
    public async Task AnOldAskThatHangsCountsFromWhenItsItemIsWantedAnew()
    {
        using var share = new Share().Has(0, AirAudioTests.Tone.Value).Has(1, AirAudioTests.Tone.Value, held: true);
        var show = Show(2, seconds: 60);
        show = show with { Playlists = [.. show.Playlists, show.Playlists[0] with { Id = "pl_two", Name = "Two" }] };
        await using var rig = new ShowRig(show, s => s with { Media = share });
        var sound = rig.Engine.StartAirAudio(AudioOut.OpenLoopback(rig.Clock));
        async Task Focus(string playlist)
        {
            await rig.Ok($"PLAYLIST FOCUS {playlist}").WaitAsync(Limit);
            rig.Advance(1);
            await rig.Ticked().WaitAsync(Limit);
        }
        try
        {
            await Go(rig, 0);
            await rig.Ok("PLAYLIST GO pl_two it_1").WaitAsync(Limit);
            await Focus("pl_two");
            Assert.True(await ShowRig.Eventually(() => share.Waiting == 1), "the file was not looked for");
            rig.Advance(2_100);
            await Focus("pl_show");
            await Plays(sound, "it_0");
            Assert.InRange(await Level(rig, sound), 0.35, 0.36);

            await Focus("pl_two");
            Assert.True(await ShowRig.Eventually(() => share.Waiting == 2), "the file was not asked for anew");
            Assert.Equal(("it_0", ""), await Said(rig));
            Assert.InRange(await Level(rig, sound), 0.35, 0.36);
            rig.Advance(1_500);
            Assert.Equal(("it_0", ""), await Said(rig));
            rig.Advance(400);
            await rig.Ticked().WaitAsync(Limit);
            Assert.Equal((null, "Tone 1's sound file does not answer: check the drive or network it is on"), await Said(rig));
            Assert.Equal(0, await Level(rig, sound));
        }
        finally
        {
            share.LetGo();
            await End(sound);
        }
    }

    /// <summary>A PANIC while a read hangs: what the read gives when the file answers at last is at the air's gain of that instant.</summary>
    [Fact]
    public async Task AFileThatAnswersAfterAPanicIsNotHeard()
    {
        await using var far = new HeldShare("tone.wav", Wav(20));
        using var share = new Share().Has(0, far.Url);
        await using var rig = new ShowRig(Show(1, seconds: 20), s => s with { Media = share });
        var sound = rig.Engine.StartAirAudio(AudioOut.OpenLoopback(rig.Clock));
        var held = Task.FromResult(0.0);
        double Peak()
        {
            var block = new float[Samples];
            sound.Output.Render(block);
            return block.Max(x => Math.Abs(x));
        }
        try
        {
            await Go(rig, 0);
            await Plays(sound, "it_0");
            Assert.InRange(await Level(rig, sound), 0.35, 0.36);
            far.Hold();
            await rig.Ok("VIDEO SEEK 15s ON pl_show").WaitAsync(Limit);
            held = Task.Run(Peak);
            await far.Asked.WaitAsync(Limit);
            await rig.Ok("PANIC RUN FADE 0").WaitAsync(Limit);
            rig.Advance(2_000);
            await rig.Ticked().WaitAsync(Limit);
            far.LetGo();
            Assert.Equal(0, await held.WaitAsync(Limit));
            for (var i = 0; i < 20; i++)
            {
                rig.Advance(10);
                Assert.Equal(0, await Task.Run(Peak).WaitAsync(Limit));
            }
        }
        finally
        {
            far.LetGo();
            share.LetGo();
            _ = await held.WaitAsync(Limit);
            await End(sound);
        }
    }

    /// <summary>The playlist that had the sound runs on when another has the focus: its item is heard until the new one's file is open, and no longer than
    /// that one is given to answer.</summary>
    [Fact]
    public async Task WhatIsNoLongerWantedFallsSilentWhereTheNextDoesNotAnswer()
    {
        using var share = new Share().Has(0, AirAudioTests.Tone.Value).Has(1, AirAudioTests.Tone.Value, held: true);
        var show = Show(2, seconds: 20);
        show = show with { Playlists = [.. show.Playlists, show.Playlists[0] with { Id = "pl_two", Name = "Two" }] };
        await using var rig = new ShowRig(show, s => s with { Media = share });
        var sound = rig.Engine.StartAirAudio(AudioOut.OpenLoopback(rig.Clock));
        try
        {
            await Go(rig, 0);
            await Plays(sound, "it_0");
            Assert.InRange(await Level(rig, sound), 0.35, 0.36);
            await rig.Ok("PLAYLIST GO pl_two it_1").WaitAsync(Limit);
            await rig.Ok("PLAYLIST FOCUS pl_two").WaitAsync(Limit);
            rig.Advance(1);
            await rig.Ticked().WaitAsync(Limit);
            Assert.True(await ShowRig.Eventually(() => share.Waiting == 1), "the file was not looked for");
            Assert.InRange(await Level(rig, sound), 0.35, 0.36);
            rig.Advance(2_000);
            await rig.Ticked().WaitAsync(Limit);
            Assert.Equal((null, "Tone 1's sound file does not answer: check the drive or network it is on"), await Said(rig));
            Assert.Equal(0, await Level(rig, sound));
            share.LetGo(1);
            await Plays(sound, "it_1");
        }
        finally
        {
            share.LetGo();
            await End(sound);
        }
    }

    [Fact]
    public async Task ANodeEndsThoughAFileDoesNotAnswer()
    {
        using var share = new Share().Has(0, AirAudioTests.Tone.Value, held: true);
        await using var rig = new ShowRig(Show(1), s => s with { Media = share });
        var sound = rig.Engine.StartAirAudio(AudioOut.OpenLoopback(rig.Clock));
        try
        {
            sound.ClosesWithin = TimeSpan.FromMilliseconds(100);
            await Go(rig, 0);
            Assert.True(await ShowRig.Eventually(() => share.Waiting == 1), "the file was not looked for");
            await End(sound);
            Assert.Equal(1, share.Waiting);
        }
        finally
        {
            share.LetGo();
        }
    }

    [Fact]
    public async Task NoMoreThanEightFilesAreWaitedForAndTheNextIsHeardOnceOneAnswers()
    {
        const int last = AirAudio.MostFiles;
        using var share = new Share();
        for (var n = 0; n < last; n++)
            share.Has(n, AirAudioTests.Tone.Value, held: true);
        share.Has(last, AirAudioTests.Tone.Value);
        await using var rig = new ShowRig(Show(last + 1), s => s with { Media = share });
        var sound = rig.Engine.StartAirAudio(AudioOut.OpenLoopback(rig.Clock));
        try
        {
            // Back and forth between two takes no more than the two.
            for (var i = 0; i < 6; i++)
                await Go(rig, i % 2);
            Assert.True(await ShowRig.Eventually(() => share.Waiting == 2), "both files are looked for");
            Assert.Equal(2, share.Asked.Length);
            for (var n = 2; n < last; n++)
                await Go(rig, n);
            Assert.True(await ShowRig.Eventually(() => share.Waiting == last), $"{share.Waiting} files are looked for");

            await Go(rig, last);
            var (item, problem) = await Said(rig);
            Assert.Null(item);
            Assert.Equal("the sound waits: 8 sound files before it have not answered; it is opened once one of them does: "
                + "check the drive or network they are on", problem);
            Assert.Equal(last, share.Asked.Length);

            share.LetGo(3);
            await Plays(sound, $"it_{last}");
            Assert.Equal(($"it_{last}", ""), await Said(rig));
            Assert.InRange(await Level(rig, sound), 0.35, 0.36);
        }
        finally
        {
            share.LetGo();
            await End(sound);
        }
    }

    [Fact]
    public async Task AShareThatStopsAnsweringAsItsItemPlaysHoldsNeitherALineNorTheNextItem()
    {
        await using var far = new HeldShare("tone.wav", Wav(20));
        using var share = new Share().Has(0, far.Url).Has(1, AirAudioTests.Tone.Value);
        await using var rig = new ShowRig(Show(2, seconds: 20), s => s with { Media = share });
        // The null output has a thread of its own, as a sound card's has.
        var sound = rig.Engine.StartAirAudio(AudioOut.OpenNull("tests have no sound card", rig.Clock));
        try
        {
            await Go(rig, 0);
            await Plays(sound, "it_0");
            Assert.True(await ShowRig.Eventually(() => sound.Output.AudioClockNs >= 0), "the item did not begin");
            far.Hold();
            await rig.Ok("VIDEO SEEK 15s ON pl_show").WaitAsync(Limit);
            await far.Asked.WaitAsync(Limit);
            Assert.Equal(("it_0", ""), await Said(rig));
            rig.Advance(2_100);
            await rig.Ticked().WaitAsync(Limit);
            Assert.Equal(("it_0", "Tone 0's sound file does not answer: check the drive or network it is on"), await Said(rig));

            await Go(rig, 1);
            await Plays(sound, "it_1");
            await Sounds(rig, sound);
            Assert.Equal(("it_1", ""), await Said(rig));
        }
        finally
        {
            far.LetGo();
            share.LetGo();
            await End(sound);
        }
    }

    [LinuxFact]
    public async Task AReadTheSystemHoldsIsLeftAndTheNextItemPlays() => await WithAReadHeld(async (rig, sound) =>
    {
        await Go(rig, 1);
        await Plays(sound, "it_1");
        await Sounds(rig, sound);
        sound.ClosesWithin = TimeSpan.FromMilliseconds(100);
        await End(sound);
    });

    /// <summary>One wait of a second for all that is held, the output's own read among it: the supervisor gives the whole engine five.</summary>
    [LinuxFact]
    public async Task ANodeWhoseOutputIsInAHeldReadEndsWithinItsOneWait() => await WithAReadHeld(async (_, sound) =>
    {
        var began = MonoClock.Instance.NowNs;
        await End(sound);
        Assert.InRange(MonoClock.Instance.NowNs - began, 0, 1_900_000_000);
    });

    /// <summary>An item plays and a read of its file is held: of a pipe whose writer falls silent, which is what a share whose machine has gone is to a
    /// reader, for the system holds the read and nothing this process does ends it.</summary>
    private static async Task WithAReadHeld(Func<ShowRig, AirAudio, Task> then)
    {
        var folder = Directory.CreateTempSubdirectory("playmap-frozen-air-");
        var pipe = Path.Combine(folder.FullName, "tone.wav");
        using (var made = Process.Start("mkfifo", [pipe])!)
            await made.WaitForExitAsync();
        // Opened both ways a pipe waits for nobody, and has a writer until this is closed.
        var far = new FileStream(pipe, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite, 1);
        using var share = new Share().Has(0, pipe).Has(1, AirAudioTests.Tone.Value);
        await using var rig = new ShowRig(Show(2), s => s with { Media = share });
        var sound = rig.Engine.StartAirAudio(AudioOut.OpenNull("tests have no sound card", rig.Clock));
        try
        {
            // Six seconds of a sound of a minute, more than is read as the file is opened, and no more.
            var written = Task.Run(() => far.Write(Wav(60).AsSpan(0, 44 + 6 * 48_000 * 4)));
            await Go(rig, 0);
            await Plays(sound, "it_0");
            Assert.True(await ShowRig.Eventually(() =>
            {
                rig.Advance(40);
                return sound.Output.ReadingSinceNs >= 0 && rig.Clock.NowNs - sound.Output.ReadingSinceNs > 200_000_000;
            }), $"no read was held: {sound.Output.FramesFed} frames");
            await written.WaitAsync(Limit);
            rig.Advance(2_000);
            await rig.Ticked().WaitAsync(Limit);
            Assert.Equal(("it_0", "Tone 0's sound file does not answer: check the drive or network it is on"), await Said(rig));
            await then(rig, sound);
        }
        finally
        {
            await far.DisposeAsync();
            await End(sound);
            folder.Delete(recursive: true);
        }
    }

    /// <summary>What plays is consumed on the clock: a fifth of a second of it.</summary>
    private static async Task Sounds(ShowRig rig, AirAudio sound)
    {
        var before = sound.Output.FramesFed;
        Assert.True(await ShowRig.Eventually(() =>
        {
            rig.Advance(10);
            return sound.Output.FramesFed - before >= 9_600;
        }), "the item is not heard");
    }

    /// <summary>The bytes of a stereo 16-bit file of a tone.</summary>
    private static byte[] Wav(int seconds)
    {
        var whole = File.ReadAllBytes(AirAudioTests.Tone.Value);
        var second = whole.AsSpan(44, 48_000 * 4);
        var file = new byte[44 + second.Length * seconds];
        whole.AsSpan(0, 44).CopyTo(file);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(4), file.Length - 8);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(40), file.Length - 44);
        for (var i = 0; i < seconds; i++)
            second.CopyTo(file.AsSpan(44 + i * second.Length));
        return file;
    }
}
