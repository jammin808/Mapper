using System.Buffers.Binary;
using System.Text.Json;
using PlayMap.Core.Model;
using PlayMap.Core.Playback;
using PlayMap.Core.Time;
using PlayMap.Engine.Show;
using PlayMap.Engine.Tests.Host;
using PlayMap.Media.Audio;
using PlayMap.Tests;
using Xunit.Abstractions;

namespace PlayMap.Engine.Tests.Show;

/// <summary>Sound on the air through OpenAL Soft's loopback device, pulled block by block against the show's hand-moved clock: the
/// on-air item's tone plays slaved to its anchor; PANIC RUN FADE 1000 halves its level half way through the fade, on the same show
/// clock as the picture, and silences it at the end; PANIC CLEAR brings it back; REWIND cues the item at its top and the sound
/// stops with the transport.</summary>
[Collection("render host")]
public sealed class AirAudioTests(ITestOutputHelper log)
{
    private const int Block = AudioOut.BlockFrames;
    private const double BlockMs = Block * 1000.0 / FfmpegAudioDecoder.SampleRate;
    internal static readonly Lazy<string> Tone = new(() => WriteTone(4));

    /// <summary>A 48 kHz stereo 16-bit WAV of a 1 kHz sine at half scale (48 samples a period: a block holds whole periods).</summary>
    private static string WriteTone(int seconds)
    {
        var frames = FfmpegAudioDecoder.SampleRate * seconds;
        var data = new byte[frames * 4];
        for (var i = 0; i < frames; i++)
        {
            var v = (short)Math.Round(Math.Sin(2 * Math.PI * i / 48.0) * 0.5 * short.MaxValue);
            BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(i * 4), v);
            BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(i * 4 + 2), v);
        }
        var path = Path.Combine(Directory.CreateTempSubdirectory("playmap-air-audio-").FullName, "tone.wav");
        using var f = File.Create(path);
        Span<byte> h = stackalloc byte[44];
        "RIFF"u8.CopyTo(h);
        BinaryPrimitives.WriteInt32LittleEndian(h[4..], 36 + data.Length);
        "WAVEfmt "u8.CopyTo(h[8..]);
        BinaryPrimitives.WriteInt32LittleEndian(h[16..], 16);
        BinaryPrimitives.WriteInt16LittleEndian(h[20..], 1);
        BinaryPrimitives.WriteInt16LittleEndian(h[22..], 2);
        BinaryPrimitives.WriteInt32LittleEndian(h[24..], FfmpegAudioDecoder.SampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(h[28..], FfmpegAudioDecoder.SampleRate * 4);
        BinaryPrimitives.WriteInt16LittleEndian(h[32..], 4);
        BinaryPrimitives.WriteInt16LittleEndian(h[34..], 16);
        "data"u8.CopyTo(h[36..]);
        BinaryPrimitives.WriteInt32LittleEndian(h[40..], data.Length);
        f.Write(h);
        f.Write(data);
        return path;
    }

    private static Project ToneShow()
    {
        var p = ShowRig.OneScreen();
        var media = new MediaItem("md_tone", "Tone", MediaKind.Audio, Tone.Value, "", 0,
            MediaInfo.Unknown with { DurationNs = 4_000_000_000, AudioCodec = "pcm_s16le", AudioChannels = 2, AudioRate = 48_000 }, []);
        var item = PlaylistItem.For("it_tone", SourceRef.Media("md_tone"), "Tone");
        return p with { Media = [media], Playlists = [new Playlist("pl_show", "Show", [item, item with { Id = "it_after", Label = "After" }], false, null)] };
    }

    /// <summary>Pulls one block with the show clock moved on by the block's length; answers its RMS.</summary>
    private static double Pull(ShowRig rig, AudioOut output, float[] buffer)
    {
        rig.Advance(BlockMs);
        output.Render(buffer);
        var sum = 0.0;
        foreach (var x in buffer)
            sum += x * (double)x;
        return Math.Sqrt(sum / buffer.Length);
    }

    /// <summary>Pulls blocks until the show clock reaches <paramref name="atNs"/>; answers the RMS of the block after it, the first
    /// whose gain was read at that instant.</summary>
    private static double At(ShowRig rig, AudioOut output, float[] buffer, long atNs)
    {
        while (rig.Now + (long)(BlockMs * 1e6) <= atNs)
            Pull(rig, output, buffer);
        rig.Clock.NowNs = atNs - (long)(BlockMs * 1e6);
        Pull(rig, output, buffer);
        return Pull(rig, output, buffer);
    }

    [Fact]
    public async Task PanicFadesTheSoundOnTheShowClockAndClearBringsItBack()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Media.Ffmpeg.FfmpegLoader.EnvironmentVariable)))
            Environment.SetEnvironmentVariable(Media.Ffmpeg.FfmpegLoader.EnvironmentVariable, "/opt/ffmpeg9/lib");
        Media.Ffmpeg.FfmpegLoader.EnsureLoaded();
        await using var rig = new ShowRig(ToneShow());
        await using var sound = rig.Engine.StartAirAudio(AudioOut.OpenLoopback(rig.Clock));
        var output = sound.Output;
        var buffer = new float[Block * FfmpegAudioDecoder.Channels];
        await rig.Ok("PLAYLIST GO pl_show");
        Assert.True(await ShowRig.Eventually(() => sound.ItemId == "it_tone"), sound.Problem);
        for (var i = 0; i < 20; i++)
            Pull(rig, output, buffer);
        var full = Pull(rig, output, buffer);
        log.WriteLine($"full {full:0.0000}");
        Assert.InRange(full, 0.35, 0.36);
        Assert.InRange(Math.Abs(output.LastErrorMs), 0, 10);
        Assert.Equal("it_tone", rig.Show().GetProperty("sound").GetProperty("item").GetString());

        var t = rig.Now;
        await rig.Ok("PANIC RUN FADE 1000");
        var half = At(rig, output, buffer, t + 500_000_000);
        log.WriteLine($"+500 ms {half:0.0000} = {half / full:0.0000} of full");
        Assert.InRange(half / full, 0.495, 0.505);
        // STATE says the air's gain at the clock's instant now (one block past half way).
        Assert.Equal(1 - (rig.Now - t) / 1e9, rig.Show().GetProperty("sound").GetProperty("gain").GetDouble(), 3);
        var end = At(rig, output, buffer, t + 1_000_000_000);
        Assert.True(end < full * 0.01, $"the fade's end read {end}");
        Assert.Equal(0, output.Resyncs);

        var c = rig.Now;
        await rig.Ok("PANIC CLEAR FADE 500");
        var back = At(rig, output, buffer, c + 500_000_000);
        log.WriteLine($"cleared {back:0.0000}");
        Assert.InRange(back / full, 0.99, 1.01);

        // REWIND: at the fade's end the item is cued at its top; its sound stops with its transport.
        var r = rig.Now;
        await rig.Ok("PANIC REWIND FADE 200");
        At(rig, output, buffer, r + 200_000_000);
        await rig.Ticked();
        var lane = rig.Engine.Playback.Lane("pl_show")!;
        Assert.Equal(("it_tone", TransportState.Cued), (lane.ItemId, lane.Clip.State));
        Assert.Equal(lane.Clip.InNs, lane.Clip.Anchor.MediaAt(rig.Now));
        Assert.True(Pull(rig, output, buffer) < 1e-4);
        Assert.True(Pull(rig, output, buffer) < 1e-4);

        // With the air's gain back at full the cued item stays silent: its transport, not the gain, holds the sound.
        await rig.Ok("PANIC CLEAR FADE 0");
        await rig.Ticked();
        Assert.Equal(1, rig.Show().GetProperty("sound").GetProperty("gain").GetDouble(), 3);
        Assert.Equal(TransportState.Cued, rig.Engine.Playback.Lane("pl_show")!.Clip.State);
        for (var i = 0; i < 4; i++)
            Assert.True(Pull(rig, output, buffer) < 1e-4, "a cued item sounded");
    }

    /// <summary>The show lane's tick with sound attached allocates nothing, idle and while an item sounds: the decoder's worker closure
    /// is made only when a decoder opens, never at Follow's entry. Measured on the lane's own thread, where the tick runs (no tick runs
    /// beside it there). An optimised build is what would make that closure at the entry: this count is the CI's Release build's, and
    /// HotPathClosureTests reads the same rule from the IL in either build.</summary>
    [Fact]
    public async Task TheLanesTickWithSoundAttachedAllocatesNothing()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Media.Ffmpeg.FfmpegLoader.EnvironmentVariable)))
            Environment.SetEnvironmentVariable(Media.Ffmpeg.FfmpegLoader.EnvironmentVariable, "/opt/ffmpeg9/lib");
        Media.Ffmpeg.FfmpegLoader.EnsureLoaded();
        await using var rig = new ShowRig(ToneShow());
        await using var sound = rig.Engine.StartAirAudio(AudioOut.OpenLoopback(rig.Clock));
        Assert.Equal(0, await TickBytesAsync(rig, sound));

        await rig.Ok("PLAYLIST GO pl_show");
        Assert.True(await ShowRig.Eventually(() => sound.ItemId == "it_tone"), sound.Problem);
        Assert.Equal(0, await TickBytesAsync(rig, sound));
        Assert.Equal("it_tone", sound.ItemId);
    }

    /// <summary>The bytes 1000 of the lane's sound steps allocate on the lane's thread (warmed first), with the show's snapshot as the
    /// lane reads it, in a window begun as every allocation window of the suites is (Allocations.Start).</summary>
    private static Task<long> TickBytesAsync(ShowRig rig, AirAudio sound) => rig.Engine.Lane.RunAsync(() =>
    {
        var snap = rig.Engine.Snapshot;
        var now = rig.Now;
        for (var i = 0; i < 20; i++)
            sound.Follow(snap, now);
        var before = Allocations.Start();
        for (var i = 0; i < 1000; i++)
            sound.Follow(snap, now);
        return Allocations.Since(before);
    });

    /// <summary>Sound plays an item at 0.5× to 2×: at a rate beyond that range the item is silent and STATE.show.sound.problem says
    /// why, with the item still the one on the air; back in range it sounds again from its place on the anchor.</summary>
    [Fact]
    public async Task AnItemAtARateSoundDoesNotPlayIsSilentAndSaysWhy()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Media.Ffmpeg.FfmpegLoader.EnvironmentVariable)))
            Environment.SetEnvironmentVariable(Media.Ffmpeg.FfmpegLoader.EnvironmentVariable, "/opt/ffmpeg9/lib");
        Media.Ffmpeg.FfmpegLoader.EnsureLoaded();
        await using var rig = new ShowRig(ToneShow());
        await using var sound = rig.Engine.StartAirAudio(AudioOut.OpenLoopback(rig.Clock));
        var output = sound.Output;
        var buffer = new float[Block * FfmpegAudioDecoder.Channels];
        await rig.Ok("PLAYLIST GO pl_show");
        Assert.True(await ShowRig.Eventually(() => sound.ItemId == "it_tone"), sound.Problem);
        for (var i = 0; i < 20; i++)
            Pull(rig, output, buffer);
        Assert.InRange(Pull(rig, output, buffer), 0.35, 0.36);

        await rig.Ok("VIDEO RATE 4 ON pl_show");
        Pull(rig, output, buffer);
        for (var i = 0; i < 4; i++)
            Assert.True(Pull(rig, output, buffer) < 1e-4, "the item sounded at 4×");
        var said = rig.Show().GetProperty("sound");
        Assert.Equal("it_tone", said.GetProperty("item").GetString());
        Assert.Contains("4×", said.GetProperty("problem").GetString(), StringComparison.Ordinal);
        Assert.Equal(0, output.Resyncs);

        await rig.Ok("VIDEO RATE 1 ON pl_show");
        Pull(rig, output, buffer);
        Assert.InRange(Pull(rig, output, buffer), 0.35, 0.36);
        Assert.Equal(("it_tone", ""), (sound.ItemId, rig.Show().GetProperty("sound").GetProperty("problem").GetString()));
        Assert.Equal(1, output.Resyncs);
        Assert.InRange(Math.Abs(output.LastErrorMs), 0, 1);
    }

    /// <summary>The tone at full, and over its last second the tone again as another item, at a quarter.</summary>
    private static Project IntoAQuarter()
    {
        var p = ToneShow();
        var list = p.Playlists[0];
        return p with
        {
            Playlists = [list with { Items = [list.Items[0], list.Items[1] with { Volume = 0.25, Transition = TransitionKind.Fade, TransitionNs = Second }] }],
        };
    }

    private const long Second = 1_000_000_000;

    /// <summary>A half-scale sine at volume 1.</summary>
    private const double Full = 0.35355;

    private static async Task<AirAudio> Playing(ShowRig rig)
    {
        FfmpegFactAttribute.UseDefaultLibraries();
        var sound = rig.Engine.StartAirAudio(AudioOut.OpenLoopback(rig.Clock));
        await rig.Ok("PLAYLIST GO pl_show");
        Assert.True(await ShowRig.Eventually(() => sound.ItemId == "it_tone"), sound.Problem);
        return sound;
    }

    /// <summary>Sets an item's volume, and lets the show lane go round once with it.</summary>
    private static async Task Louder(ShowRig rig, string item, double volume)
    {
        var r = await rig.Engine.EditAsync(ShowRig.Desk, "volume", p => p with { Playlists = p.Playlists.Update("pl_show", l => l with { Items = l.Items.Update(item, i => i with { Volume = volume }) }) });
        Assert.True(r.Changed, r.Effect);
        rig.Advance(BlockMs);
        await rig.Ticked();
    }

    /// <summary>Moves the show to an instant and waits for the item that comes in to sound.</summary>
    private static async Task ComesIn(ShowRig rig, AirAudio sound, long atNs)
    {
        rig.Clock.NowNs = atNs;
        Assert.True(await ShowRig.Eventually(() => sound.ItemId == "it_after"), sound.Problem);
    }

    /// <summary>The level of every block from now to an instant, over the volume: the least and the most, past the blocks a sound starts or
    /// changes in.</summary>
    private (double Least, double Most) Levels(ShowRig rig, AirAudio sound, long untilNs, string what)
    {
        var buffer = new float[Block * FfmpegAudioDecoder.Channels];
        for (var i = 0; i < 4; i++)
            Pull(rig, sound.Output, buffer);
        var (least, most) = (double.MaxValue, 0.0);
        while (rig.Now < untilNs)
        {
            var at = Pull(rig, sound.Output, buffer) / Full;
            (least, most) = (Math.Min(least, at), Math.Max(most, at));
        }
        log.WriteLine($"{what}: {least:0.0000} to {most:0.0000} of the tone");
        return (least, most);
    }

    private static void AssertAt(double volume, (double Least, double Most) levels)
    {
        Assert.InRange(levels.Least, volume * 0.99, volume * 1.01);
        Assert.InRange(levels.Most, volume * 0.99, volume * 1.01);
    }

    /// <summary>An item that fades in sounds at its own volume from its first instant, through the switch and after it, whether the list
    /// or a hand brings it in, and the lane's tick allocates nothing for it.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnItemThatFadesInSoundsAtItsOwnVolumeFromItsFirstInstant(bool byHand)
    {
        await using var rig = new ShowRig(IntoAQuarter());
        var start = rig.Now;
        await using var sound = await Playing(rig);
        AssertAt(1, Levels(rig, sound, start + Second, "the first item"));
        if (byHand)
            await rig.Ok("PLAYLIST NEXT pl_show");
        var shows = rig.Engine.Playback.Lane("pl_show")!.NextShowsAtNs;
        Assert.Equal(byHand ? rig.Now : start + 3 * Second, shows);

        await ComesIn(rig, sound, shows + 100_000_000);
        AssertAt(0.25, Levels(rig, sound, shows + 900_000_000, "in the fade"));
        Assert.Equal("it_tone", rig.Engine.Playback.Lane("pl_show")!.ItemId);
        Assert.Equal(0, await TickBytesAsync(rig, sound));
        AssertAt(0.25, Levels(rig, sound, shows + 1_100_000_000, "over the switch"));
        Assert.True(await ShowRig.Eventually(() => rig.Engine.Playback.Lane("pl_show")!.ItemId == "it_after"));
        AssertAt(0.25, Levels(rig, sound, shows + 1_500_000_000, "alone"));
    }

    /// <summary>The first block of an item that comes in is at its own volume, before the lane has gone round again.</summary>
    [Fact]
    public async Task AnItemsFirstBlockIsAtItsOwnVolume()
    {
        await using var rig = new ShowRig(IntoAQuarter());
        await using var sound = await Playing(rig);
        var buffer = new float[Block * FfmpegAudioDecoder.Channels];
        AssertAt(1, Levels(rig, sound, rig.Now + Second / 2, "the first item"));
        await rig.Ok("PLAYLIST NEXT pl_show");
        var peak = await rig.Engine.Lane.RunAsync(() =>
        {
            rig.Advance(BlockMs);
            for (var i = 0; i < 10_000 && sound.ItemId != "it_after"; i++)
            {
                Thread.Sleep(1);
                sound.Follow(rig.Engine.Snapshot, rig.Now);
            }
            sound.Output.Render(buffer);
            return buffer.Max();
        });
        Assert.Equal("it_after", sound.ItemId);
        Assert.InRange(peak, 0.124, 0.126);
    }

    /// <summary>An item that takes over from a louder one is never heard at that one's volume, whenever the output's thread reads.</summary>
    [Fact]
    public async Task AnItemThatTakesOverIsNeverHeardAtTheVolumeOfTheOneBefore()
    {
        var silent = await File.ReadAllBytesAsync(Tone.Value);
        silent.AsSpan(44).Clear();
        var file = Path.Combine(Directory.CreateTempSubdirectory("playmap-air-audio-").FullName, "silent.wav");
        await File.WriteAllBytesAsync(file, silent);
        var p = ToneShow();
        var list = p.Playlists[0];
        await using var rig = new ShowRig(p with
        {
            Media = [p.Media[0], p.Media[0] with { Id = "md_silent", Location = file }],
            Playlists = [list with { Items = [PlaylistItem.For("it_tone", SourceRef.Media("md_silent"), "Silent") with { Volume = 4 }, list.Items[1] with { Volume = 0.05 }] }],
        });
        await using var sound = await Playing(rig);
        var (stop, most) = (false, 0f);
        var output = new Thread(() =>
        {
            var block = new float[32 * FfmpegAudioDecoder.Channels];
            while (!Volatile.Read(ref stop))
            {
                sound.Output.Render(block);
                most = Math.Max(most, block.Max());
            }
        });
        output.Start();
        try
        {
            for (var i = 0; i < 200; i++)
            {
                var item = i % 2 == 0 ? "it_after" : "it_tone";
                await rig.Ok("PLAYLIST GO pl_show " + item);
                rig.Advance(1);
                Assert.True(await ShowRig.Eventually(() => sound.ItemId == item), sound.Problem);
                await Task.Delay(2);
            }
        }
        finally
        {
            Volatile.Write(ref stop, true);
            output.Join();
        }
        Assert.InRange(most, 0.02, 0.0255);
    }

    /// <summary>The volume of an item that waits, or that is coming in, is the one its record has now, which is the one it is loaded with at
    /// the switch: nobody hears the switch.</summary>
    [Fact]
    public async Task AVolumeThatIsSetBeforeTheSwitchIsHeardInTheFade()
    {
        await using var rig = new ShowRig(IntoAQuarter());
        var shows = rig.Now + 3 * Second;
        await using var sound = await Playing(rig);
        await Louder(rig, "it_after", 0.5);
        AssertAt(1, Levels(rig, sound, shows - 2 * Second, "the first item"));

        await ComesIn(rig, sound, shows + 100_000_000);
        AssertAt(0.5, Levels(rig, sound, shows + 400_000_000, "in the fade"));
        await Louder(rig, "it_after", 0.75);
        AssertAt(0.75, Levels(rig, sound, shows + 900_000_000, "set in the fade"));
        AssertAt(0.75, Levels(rig, sound, shows + 1_100_000_000, "over the switch"));
        Assert.True(await ShowRig.Eventually(() => rig.Engine.Playback.Lane("pl_show")!.ItemId == "it_after"));
        AssertAt(0.75, Levels(rig, sound, shows + 1_500_000_000, "alone"));
    }

    /// <summary>The volume of the item that sounds, edited, is read at the output's next step and reached by the one after, with no tick of the
    /// lane between, and so is the edit taken back.</summary>
    [Fact]
    public async Task AnEditOfTheSoundingItemsVolumeIsHeardAtOnce()
    {
        await using var rig = new ShowRig(ToneShow());
        await using var sound = await Playing(rig);
        AssertAt(1, Levels(rig, sound, rig.Now + Second / 2, "before"));
        foreach (var (line, volume) in new[] { ("SET it_tone volume 0.25", 0.25), ("UNDO", 1), ("REDO", 0.25), ("SET it_tone volume 0.5", 0.5) })
        {
            await rig.Ok(line);
            var buffer = new float[Block * FfmpegAudioDecoder.Channels];
            // The step that reads the volume, then the one that goes to it.
            Pull(rig, sound.Output, buffer);
            Pull(rig, sound.Output, buffer);
            Assert.InRange(Pull(rig, sound.Output, buffer) / Full, volume * 0.99, volume * 1.01);
        }
        Assert.Equal(0, sound.Output.Resyncs);
    }

    /// <summary>A show of one file, made of <paramref name="how"/> by the ffmpeg tool.</summary>
    internal static async Task<(Project Show, string File)> FileShowAsync(string name, params string[] how)
    {
        var file = Path.Combine(Directory.CreateTempSubdirectory("playmap-air-audio-").FullName, name);
        var psi = new System.Diagnostics.ProcessStartInfo(Host.FfmpegFactAttribute.Tool()!) { UseShellExecute = false, RedirectStandardError = true };
        foreach (var a in (string[])["-hide_banner", "-loglevel", "error", "-y", .. how, file])
            psi.ArgumentList.Add(a);
        using var p = System.Diagnostics.Process.Start(psi)!;
        var errors = await p.StandardError.ReadToEndAsync();
        await p.WaitForExitAsync();
        Assert.True(p.ExitCode == 0, errors);
        var show = ToneShow();
        return (show with { Media = [show.Media[0] with { Location = file, Info = show.Media[0].Info with { DurationNs = 8_000_000_000 } }] }, file);
    }

    /// <summary>The tone in a film whose picture begins half a second before it.</summary>
    internal static async Task<string> LateAsync() =>
        (await FileShowAsync("late.mov", "-f", "lavfi", "-i", "testsrc2=s=64x64:r=25:d=4", "-itsoffset", "0.5", "-i", Tone.Value, "-c:v", "mpeg4", "-c:a", "alac")).File;

    /// <summary>A film that fades in and whose sound begins later is silent until then, inside the fade, and sounds at its own volume.</summary>
    [Host.FfmpegFact]
    public async Task AFadeIntoAFilmWithALateSoundIsSilentThenAtItsVolume()
    {
        var p = IntoAQuarter();
        var list = p.Playlists[0];
        await using var rig = new ShowRig(p with
        {
            Media = [p.Media[0], p.Media[0] with { Id = "md_late", Location = await LateAsync() }],
            Playlists = [list with { Items = [list.Items[0], list.Items[1] with { Source = SourceRef.Media("md_late") }] }],
        });
        var shows = rig.Now + 3 * Second;
        await using var sound = await Playing(rig);
        AssertAt(1, Levels(rig, sound, rig.Now + Second, "the first item"));
        await ComesIn(rig, sound, shows + 50_000_000);
        Assert.Equal((0.0, 0.0), Levels(rig, sound, shows + 480_000_000, "before its sound"));
        rig.Clock.NowNs = shows + 520_000_000;
        AssertAt(0.25, Levels(rig, sound, shows + 950_000_000, "in the fade"));
        AssertAt(0.25, Levels(rig, sound, shows + 1_300_000_000, "over the switch"));
        Assert.Equal("", sound.Problem);
    }

    /// <summary>A film whose sound begins half a second after its picture sounds then on the air: silent until its item's half second.</summary>
    [Host.FfmpegFact]
    public async Task SoundThatBeginsAfterItsPictureSoundsWhereItBegins()
    {
        var show = ToneShow();
        await using var rig = new ShowRig(show with { Media = [show.Media[0] with { Location = await LateAsync() }] });
        await using var sound = rig.Engine.StartAirAudio(AudioOut.OpenLoopback(rig.Clock));
        var buffer = new float[Block * FfmpegAudioDecoder.Channels];
        await rig.Ok("PLAYLIST GO pl_show");
        Assert.True(await ShowRig.Eventually(() => sound.ItemId == "it_tone"), sound.Problem);
        var anchor = rig.Engine.Playback.Lane("pl_show")!.Clip.Anchor;
        var began = -1L;
        while (began < 0 && anchor.MediaAt(rig.Now) < 3_000_000_000)
        {
            if (Pull(rig, sound.Output, buffer) > 0.05)
                began = anchor.MediaAt(rig.Now);
        }
        log.WriteLine($"heard from {began / 1e6:0.0} ms");
        Assert.InRange(began, 480_000_000, 540_000_000);
        for (var i = 0; i < 20; i++)
            Pull(rig, sound.Output, buffer);
        Assert.InRange(Pull(rig, sound.Output, buffer), 0.35, 0.36);
        Assert.Equal("", sound.Problem);
    }

    /// <summary>A file cut short, on the air: it sounds as far as it goes, then STATE says why its item is silent, with no folder in it, and says
    /// nothing once the item has left.</summary>
    [Host.FfmpegFact]
    public async Task AFileCutShortSaysSoWhileItsItemIsOnTheAir()
    {
        var (show, file) = await FileShowAsync("cut.m4a", "-i", Tone.Value, "-c:a", "aac", "-movflags", "+faststart");
        var whole = await File.ReadAllBytesAsync(file);
        await File.WriteAllBytesAsync(file, whole[..(whole.Length / 2)]);
        await using var rig = new ShowRig(show);
        await using var sound = rig.Engine.StartAirAudio(AudioOut.OpenLoopback(rig.Clock));
        var buffer = new float[Block * FfmpegAudioDecoder.Channels];
        string Said() => rig.Show().GetProperty("sound").GetProperty("problem").GetString()!;
        await rig.Ok("PLAYLIST GO pl_show");
        Assert.True(await ShowRig.Eventually(() => sound.ItemId == "it_tone"), sound.Problem);
        for (var i = 0; i < 20; i++)
            Pull(rig, sound.Output, buffer);
        Assert.InRange(Pull(rig, sound.Output, buffer), 0.34, 0.37);
        Assert.Equal("", Said());
        for (var i = 0; i * BlockMs < 3000; i++)
            Pull(rig, sound.Output, buffer);
        Assert.Matches("^cut\\.m4a's sound ends at 0:0[12], but the file says 0:0[0-9]: it may be cut short, copy it again$", Said());
        Assert.Equal("it_tone", sound.ItemId);
        await rig.Ok("PLAYLIST NEXT pl_show");
        Assert.True(await ShowRig.Eventually(() => sound.ItemId == "it_after"), sound.Problem);
        Assert.Equal("", Said());
    }

    /// <summary>The air's sound runs on the node's own clock: an output on another clock names no leader instant, so it is refused
    /// and the node plays no sound.</summary>
    [Fact]
    public async Task AnOutputOnAnotherClockIsRefused()
    {
        await using var rig = new ShowRig();
        using var stranger = AudioOut.OpenNull("on a clock of its own", new ManualClock(0));
        Assert.Throws<ArgumentException>(() => rig.Engine.StartAirAudio(stranger));
        Assert.Null(rig.Engine.AirSound);
        Assert.Equal(JsonValueKind.Null, rig.Show().GetProperty("sound").ValueKind);
    }

    /// <summary>An item's volume above 1 is heard over a master below full: it is their product that scales the sound.</summary>
    [Fact]
    public async Task AVolumeAboveOneIsHeardUnderALowerMaster()
    {
        var p = ToneShow();
        var list = p.Playlists[0];
        await using var rig = new ShowRig(p with { Playlists = [list with { Items = [list.Items[0] with { Volume = 1.6 }, list.Items[1]] }] });
        await rig.Ok("MASTER 50");
        await using var sound = await Playing(rig);
        AssertAt(0.8, Levels(rig, sound, rig.Now + Second / 2, "volume 1.6 under a master of 50"));
    }

    [Fact]
    public async Task TheItemsVolumeScalesTheSoundAndAFileWithNoSoundSaysWhy()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Media.Ffmpeg.FfmpegLoader.EnvironmentVariable)))
            Environment.SetEnvironmentVariable(Media.Ffmpeg.FfmpegLoader.EnvironmentVariable, "/opt/ffmpeg9/lib");
        Media.Ffmpeg.FfmpegLoader.EnsureLoaded();
        var broken = Path.Combine(Directory.CreateTempSubdirectory("playmap-air-audio-").FullName, "broken.wav");
        await File.WriteAllBytesAsync(broken, "not a sound file at all"u8.ToArray());
        var p = ToneShow();
        var list = p.Playlists[0];
        var bad = new MediaItem("md_bad", "Broken", MediaKind.Audio, broken, "", 0,
            MediaInfo.Unknown with { DurationNs = 4_000_000_000, AudioCodec = "pcm_s16le", AudioChannels = 2, AudioRate = 48_000 }, []);
        p = p with
        {
            Media = [.. p.Media, bad],
            Playlists = [list with { Items = [list.Items[0] with { Volume = 0.5 }, PlaylistItem.For("it_bad", SourceRef.Media("md_bad"), "Broken")] }],
        };
        await using var rig = new ShowRig(p);
        await using var sound = rig.Engine.StartAirAudio(AudioOut.OpenLoopback(rig.Clock));
        var output = sound.Output;
        var buffer = new float[Block * FfmpegAudioDecoder.Channels];

        // A half-scale sine at the item's volume 0.5: RMS 0.5 × 0.5 / √2.
        await rig.Ok("PLAYLIST GO pl_show");
        Assert.True(await ShowRig.Eventually(() => sound.ItemId == "it_tone"), sound.Problem);
        for (var i = 0; i < 20; i++)
            Pull(rig, output, buffer);
        var level = Pull(rig, output, buffer);
        log.WriteLine($"volume 0.5 {level:0.0000}");
        Assert.InRange(level, 0.175, 0.179);

        // An item whose file holds no sound this node can play: silence, and STATE says why.
        await rig.Ok("PLAYLIST NEXT pl_show");
        Assert.True(await ShowRig.Eventually(() => sound.Problem.Length > 0), rig.Show().GetProperty("sound").ToString());
        // The problem and the silence land on the same tick: STATE never names the problem with the item before it still sounding.
        var said = rig.Show().GetProperty("sound");
        Assert.Contains("broken.wav", said.GetProperty("problem").GetString(), StringComparison.Ordinal);
        Assert.Equal(JsonValueKind.Null, said.GetProperty("item").ValueKind);
        Assert.Null(sound.ItemId);
        for (var i = 0; i < 4; i++)
            Assert.True(Pull(rig, output, buffer) < 1e-4, "the broken item sounded");
    }

    [Fact]
    public async Task WhenTheSourceDoesNotResolveTheSoundIsThePlayedVersions()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Media.Ffmpeg.FfmpegLoader.EnvironmentVariable)))
            Environment.SetEnvironmentVariable(Media.Ffmpeg.FfmpegLoader.EnvironmentVariable, "/opt/ffmpeg9/lib");
        Media.Ffmpeg.FfmpegLoader.EnsureLoaded();
        // The source is on a drive that is gone; its optimised version (with the same sound) is in this node's store.
        var sourceHash = "sha256:" + new string('a', 64);
        var versionHash = "sha256:" + new string('b', 64);
        var recipe = Core.Media.Optimise.Recipe.For("hap", EncodeQuality.Show);
        var info = MediaInfo.Unknown with { DurationNs = 4_000_000_000, AudioCodec = "pcm_s16le", AudioChannels = 2, AudioRate = 48_000 };
        var version = new MediaVersion("mv_tone", "hap", recipe.Canonical(), recipe.Key(sourceHash), versionHash, 1, info with { VideoCodec = "hap" },
            new VersionQuality(40, 39, 3, 0), "hapenc/1", "0badc0de", 1);
        var p = ToneShow();
        var source = p.Media[0] with { Location = "/nowhere/unmounted/tone.mov", ContentHash = sourceHash, Versions = [version] };
        await using var rig = new ShowRig(p with { Media = [source] }, s => s with { Media = new StoreOnly(versionHash, Tone.Value) });
        await using var sound = rig.Engine.StartAirAudio(AudioOut.OpenLoopback(rig.Clock));
        var buffer = new float[Block * FfmpegAudioDecoder.Channels];
        await rig.Ok("PLAYLIST GO pl_show");
        Assert.True(await ShowRig.Eventually(() => sound.ItemId == "it_tone"), sound.Problem);
        for (var i = 0; i < 20; i++)
            Pull(rig, sound.Output, buffer);
        Assert.InRange(Pull(rig, sound.Output, buffer), 0.35, 0.36);
    }
}

/// <summary>A media edge whose store holds one file, by its hash; nothing else resolves.</summary>
internal sealed class StoreOnly(string hash, string path) : IMediaBackend
{
    public Task<MediaImport> ImportAsync(string location, IProgress<double>? progress, CancellationToken ct) =>
        throw new NotSupportedException("this test imports nothing");

    public Core.Media.IVideoSource? Open(MediaItem item) => null;

    public MediaReadiness Readiness(MediaItem item) => new(true, true, true, true, "ready");

    public string? PathForHash(string contentHash) => string.Equals(contentHash, hash, StringComparison.Ordinal) ? path : null;
}
