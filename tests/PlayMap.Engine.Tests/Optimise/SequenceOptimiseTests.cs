using System.Diagnostics;
using System.Text.Json;
using PlayMap.Core.Media;
using PlayMap.Core.Media.Optimise;
using PlayMap.Core.Model;
using PlayMap.Core.Wire;
using PlayMap.Engine.Optimise;
using PlayMap.Engine.Tests.Host;

namespace PlayMap.Engine.Tests.Optimise;

/// <summary>An image sequence through the queue and the real worker: what is queued and what is refused before the work, with its words; the
/// version that is recorded; and a job whose rate or pictures move under it, which records nothing.</summary>
[Collection("render host")]
public sealed class SequenceOptimiseTests
{
    private static async Task<string> Import(OptimiseRig rig, string location, string name = "Titles")
    {
        using var reply = JsonDocument.Parse(await rig.Ok($"MEDIA IMPORT {WireGrammar.Quote(location)} {name}"));
        var id = reply.RootElement.GetProperty("id").GetString()!;
        await rig.Until(() => rig.Engine.Store.Project.FindMedia(id) is { ContentHash.Length: > 0 }, "the import");
        return id;
    }

    /// <summary>The first pictures of the set Patterns wrote, in a folder of their own with no list beside them, so with no rate.</summary>
    private static string Title(OptimiseRig rig, int pictures = 6)
    {
        var folder = Directory.CreateDirectory(Path.Combine(rig.Dir.FullName, "title")).FullName;
        foreach (var file in Directory.EnumerateFiles(OverColours.PatternsFolder()).Order(StringComparer.Ordinal).Take(pictures))
            File.Copy(file, Path.Combine(folder, Path.GetFileName(file)));
        return folder;
    }

    private static string Grey(OptimiseRig rig, string name = "grey", int pictures = 5) =>
        SequenceClips.Folder(rig.Dir.FullName, name, [.. Enumerable.Range(0, pictures).Select(i => $"g_{i:00000}.png")]);

    private static async Task<(string Job, string Effect, JsonElement Row)> Queue(OptimiseRig rig, string line)
    {
        var reply = await rig.Run(line);
        Assert.True(reply.Ok, reply.Payload);
        using var doc = JsonDocument.Parse(reply.Payload!);
        var row = Assert.Single(doc.RootElement.GetProperty("jobs").EnumerateArray()).Clone();
        return (row.GetProperty("id").GetString()!, reply.Effect!, row);
    }

    private static async Task<OptimiseJob> Ended(OptimiseRig rig, string job)
    {
        await rig.Until(() => JobStates.IsOver(rig.Job(job).State), "the job's end");
        return rig.Job(job);
    }

    private static async Task<string> Refused(OptimiseRig rig, string line)
    {
        var before = rig.Service.Jobs.Count;
        var reply = await rig.Run(line);
        Assert.False(reply.Ok, reply.Payload);
        Assert.Equal(before, rig.Service.Jobs.Count);
        return reply.Payload!;
    }

    private static MediaItem Item(OptimiseRig rig, string id) => rig.Engine.Store.Project.FindMedia(id)!;

    [FfmpegFact]
    public async Task ATitleBecomesHapQAlphaAndGreyPicturesHapQAsTheRulesSay()
    {
        await using var rig = OptimiseRig.Start();
        var title = await Import(rig, Title(rig));
        await rig.Ok($"MEDIA RATE {title} 50");
        var (job, effect, row) = await Queue(rig, $"MEDIA OPTIMISE {title}");
        Assert.Equal(("optimising 1 sequence in the background", "hap-q-alpha", "6 pictures at 50/1, 0.12 s, at most 5 MB"),
            (effect, row.GetProperty("to").GetString(), row.GetProperty("words").GetString()));
        Assert.Equal("words", row.EnumerateObject().Last().Name);
        var ended = await Ended(rig, job);
        Assert.True(ended.State == JobStates.Done, ended.Words);
        Assert.Matches("^no audio; \\d+\\.\\d dB average, \\d+\\.\\d dB lowest$", ended.Words);
        var version = Assert.Single(Item(rig, title).Versions);
        Assert.Equal((ended.Key, "hap-q-alpha", "hap_q_alpha", 960, 540, "50/1", 120_000_000L), (version.Key, version.To, version.Info.VideoCodec, version.Info.Width, version.Info.Height, version.Info.FrameRate, version.Info.DurationNs));
        Assert.StartsWith("hapenc/1+seq/1 · gl-frag/1 · ", version.Encoder, StringComparison.Ordinal);
        Assert.True(version.Quality.PsnrMin >= 40, $"{version.Quality}");
        Assert.Contains("already has HAP Q Alpha", await Refused(rig, $"MEDIA OPTIMISE {title}"), StringComparison.Ordinal);

        // ALL takes sequences in beside clips; one with no rate is told so where the others are queued.
        var grey = await Import(rig, Grey(rig), "Grey");
        var clip = await rig.ImportAsync(OptimiseClips.Mpeg4WithAudio(rig.Dir.FullName, 1920, 1080, 0.2), "Clip");
        using (var all = JsonDocument.Parse(await rig.Ok("MEDIA OPTIMISE ALL")))
        {
            Assert.Equal([clip], all.RootElement.GetProperty("jobs").EnumerateArray().Select(j => j.GetProperty("media").GetString()));
            Assert.Equal($"Grey has no rate — MEDIA RATE {grey} 50 (it plays at 25 until then)",
                all.RootElement.GetProperty("skipped").EnumerateArray().Single(s => s.GetProperty("media").GetString() == grey).GetProperty("why").GetString());
        }
        await rig.Ok($"MEDIA RATE {grey} 24000/1001");
        (job, _, row) = await Queue(rig, "MEDIA OPTIMISE ALL");
        Assert.Equal(("hap-q", "5 pictures at 24000/1001, 0.21 s, at most 1 MB"), (row.GetProperty("to").GetString(), row.GetProperty("words").GetString()));
        ended = await Ended(rig, job);
        Assert.True(ended.State == JobStates.Done, ended.Words);
        Assert.Equal(("hap_q", "24000/1001"), Assert.Single(Item(rig, grey).Versions) is { } g ? (g.Info.VideoCodec, g.Info.FrameRate) : default);
    }

    [FfmpegFact]
    public async Task TheSummaryCountsClipsAndSequencesApart()
    {
        await using var rig = OptimiseRig.Start(options: OptimiseRig.HeldAtFirstFrame());
        foreach (var name in new[] { "a", "b" })
            await rig.ImportAsync(OptimiseClips.Mpeg4WithAudio(rig.Dir.FullName, 64, 48, 0.4 + (name == "a" ? 0 : 0.2), name + ".mp4"), name);
        var grey = await Import(rig, Grey(rig));
        await rig.Ok($"MEDIA RATE {grey} 50");
        var reply = await rig.Run("MEDIA OPTIMISE ALL TO hap");
        Assert.Equal("optimising 2 clips and 1 sequence in the background", reply.Effect);
        await rig.Ok("MEDIA OPTIMISE CANCEL ALL");
    }

    [FfmpegFact]
    public async Task WhatASequenceLacksIsSaidBeforeAnythingIsQueued()
    {
        await using var rig = OptimiseRig.Start();
        var folder = Title(rig);
        var title = await Import(rig, folder);
        Assert.Equal($"nothing to do: Titles: Titles has no rate — MEDIA RATE {title} 50 (it plays at 25 until then)", await Refused(rig, $"MEDIA OPTIMISE {title}"));
        await rig.Ok($"MEDIA RATE {title} 50");
        // The first picture of the title is clear: a codec without alpha would make it black over the stage.
        foreach (var to in new[] { "hap", "hap-q" })
            Assert.Equal("nothing to do: Titles: p0001_960x540_00000.png is not opaque — optimise it TO hap-q-alpha", await Refused(rig, $"MEDIA OPTIMISE {title} TO {to}"));

        var last = Directory.EnumerateFiles(folder).Order(StringComparer.Ordinal).Last();
        File.Copy(last, last.Replace("00005", "00006", StringComparison.Ordinal));
        Assert.Equal("nothing to do: Titles: the pictures are not the ones imported (6, now 7) — import the folder again", await Refused(rig, $"MEDIA OPTIMISE {title}"));
        File.Delete(last.Replace("00005", "00006", StringComparison.Ordinal));
        File.AppendAllText(last, " ");
        Assert.Equal("nothing to do: Titles: the pictures are not the ones imported (their size is another now) — import the folder again", await Refused(rig, $"MEDIA OPTIMISE {title}"));

        var gap = Grey(rig, "gap");
        File.Delete(Path.Combine(gap, "g_00002.png"));
        var holed = await Import(rig, gap, "Holed");
        await rig.Ok($"MEDIA RATE {holed} 50");
        Assert.Equal("nothing to do: Holed: 1 picture missing, first 00002", await Refused(rig, $"MEDIA OPTIMISE {holed}"));

        var still = Path.Combine(rig.Dir.FullName, "still.png");
        SequenceClips.Picture(still, 90);
        var image = await Import(rig, still, "Still");
        Assert.Equal("nothing to do: Still: only video clips and image sequences are optimised", await Refused(rig, $"MEDIA OPTIMISE {image} TO hap"));
        Assert.Empty(rig.Service.Jobs);
    }

    [FfmpegFact]
    public async Task PicturesInLinearLightAreKeptAndNoCodecIsMadeOfThem()
    {
        await using var rig = OptimiseRig.Start();
        var folder = Directory.CreateDirectory(Path.Combine(rig.Dir.FullName, "sky")).FullName;
        for (var i = 0; i < 4; i++)
            File.WriteAllBytes(Path.Combine(folder, $"sky_{i:000}.hdr"), Radiance((byte)(130 + i)));
        var sky = await Import(rig, folder, "Sky");
        await rig.Ok($"MEDIA RATE {sky} 50");
        Assert.Equal("nothing to do: Sky: HDR source (linear light): kept as it is — a HAP HDR encoder arrives next round", await Refused(rig, $"MEDIA OPTIMISE {sky}"));
        Assert.Equal("nothing to do: Sky: HDR source (linear light): HAP Q would clip its range — a HAP HDR encoder arrives next round",
            await Refused(rig, $"MEDIA OPTIMISE {sky} TO hap-q"));

        // A Radiance picture of one colour, its texels not packed: red at 128/256 of 2^(exponent - 128).
        static byte[] Radiance(byte exponent) =>
            [.. "#?RADIANCE\nFORMAT=32-bit_rle_rgbe\n\n-Y 18 +X 32\n"u8, .. Enumerable.Range(0, 32 * 18).SelectMany(_ => new byte[] { 128, 64, 32, exponent })];
    }

    /// <summary>A job whose pictures cannot even be looked at fails by itself and says why: it keeps no worker, and the jobs behind it are made.
    /// </summary>
    [FfmpegFact]
    public async Task AJobThatCannotBeLookedAtHoldsNoneOfThoseBehindIt()
    {
        await using var rig = OptimiseRig.Start(options: OptimiseRig.HeldAtFirstFrame());
        var (first, lost, last) = await Three(rig);
        // No path at all, as a show written by hand can hold.
        await rig.Engine.Lane.RunAsync(() => rig.Engine.Store.Replace(rig.Engine.Store.Project with
        {
            Media = rig.Engine.Store.Project.Media.Update(lost.Media, m => m with { Location = "no\0path" }),
        }, "the test's show"));
        await rig.Ok($"MEDIA OPTIMISE RESUME {first.Id}");
        Assert.True((await Ended(rig, last.Id)).State == JobStates.Done, rig.Job(last.Id).Words);
        Assert.Equal(JobStates.Failed, rig.Job(lost.Id).State);
        Assert.StartsWith("it could not be started: ", rig.Job(lost.Id).Words, StringComparison.Ordinal);
        Assert.Contains(rig.Engine.Journal.Recent(50), r => r.Text.StartsWith($"{lost.Id} failed: it could not be started: ", StringComparison.Ordinal));
        Assert.True(rig.Job(first.Id).State == JobStates.Done, rig.Job(first.Id).Words);
    }

    [UnlistedFolderFact]
    public async Task AFolderThatCannotBeListedIsSaidByNameAndHoldsNoneOfThoseBehindIt()
    {
        await using var rig = OptimiseRig.Start(options: OptimiseRig.HeldAtFirstFrame());
        var (first, lost, last) = await Three(rig);
        const string words = "the folder cannot be read: Access to the path 'lost' is denied.";
        using (new UnlistedFolder(Path.Combine(rig.Dir.FullName, "lost")))
        {
            Assert.Equal("nothing to do: Lost: " + words, await Refused(rig, $"MEDIA OPTIMISE {lost.Media} TO hap"));
            await rig.Ok($"MEDIA OPTIMISE RESUME {first.Id}");
            Assert.Equal((JobStates.Failed, words), await Ended(rig, lost.Id) is { } j ? (j.State, j.Words) : default);
            Assert.True((await Ended(rig, last.Id)).State == JobStates.Done, rig.Job(last.Id).Words);
        }
    }

    /// <summary>Three jobs: the first held at its first picture, and two that wait behind it.</summary>
    private static async Task<(OptimiseJob First, OptimiseJob Lost, OptimiseJob Last)> Three(OptimiseRig rig)
    {
        var ids = new List<string>();
        foreach (var (name, pictures) in new[] { ("First", 3), ("Lost", 4), ("Last", 5) })
        {
            ids.Add(await Import(rig, Grey(rig, name.ToLowerInvariant(), pictures), name));
            await rig.Ok($"MEDIA RATE {ids[^1]} 50");
        }
        var (running, _, _) = await Queue(rig, $"MEDIA OPTIMISE {ids[0]}");
        await rig.Until(() => rig.Job(running).FramesDone >= 1, "the first picture");
        await rig.PauseRunningAsync(running);
        var (lost, _, _) = await Queue(rig, $"MEDIA OPTIMISE {ids[1]}");
        var (last, _, _) = await Queue(rig, $"MEDIA OPTIMISE {ids[2]}");
        return (rig.Job(running), rig.Job(lost), rig.Job(last));
    }

    /// <summary>Patterns' list stands by the set: its rate comes with the import, and one somebody has said that is another refuses.</summary>
    [FfmpegFact]
    public async Task PatternsListAtAnotherRateRefuses()
    {
        await using var rig = OptimiseRig.Start();
        var title = await Import(rig, OverColours.PatternsFolder());
        Assert.Equal("50/1", Item(rig, title).Info.FrameRate);
        await rig.Ok($"MEDIA RATE {title} 25");
        Assert.Equal($"nothing to do: Titles: Patterns' list says 50/1, Titles has 25/1 — MEDIA RATE {title} 50/1", await Refused(rig, $"MEDIA OPTIMISE {title}"));
        await rig.Ok($"MEDIA RATE {title} 50/1");
        await rig.Ok($"MEDIA OPTIMISE {title}");
        await rig.Ok("MEDIA OPTIMISE CANCEL ALL");
    }

    [FfmpegFact]
    public async Task AShortDiskIsSaidWhileSomebodyIsAsking()
    {
        await using var rig = OptimiseRig.Start(settings: s => s with { MinFreeGb = 9_000_000 });
        var grey = await Import(rig, Grey(rig));
        await rig.Ok($"MEDIA RATE {grey} 50");
        Assert.Matches(@"^nothing to do: Titles: needs 0\.0 GB \+ 9000000 GB margin; [0-9.]+ GB free beside ", await Refused(rig, $"MEDIA OPTIMISE {grey}"));
    }

    [FfmpegFact]
    public async Task ItIsQueuedOnceAndNotAtAllOnAnArmedNode()
    {
        await using var rig = OptimiseRig.Start(options: OptimiseRig.HeldAtFirstFrame());
        var grey = await Import(rig, Grey(rig));
        await rig.Ok($"MEDIA RATE {grey} 50");
        rig.Gate.IsArmed = true;
        Assert.Equal("optimise runs in rehearsal, not on an armed node — disarm first", await Refused(rig, $"MEDIA OPTIMISE {grey}"));
        rig.Gate.IsArmed = false;
        var (job, _, _) = await Queue(rig, $"MEDIA OPTIMISE {grey}");
        Assert.Equal($"nothing to do: Titles: already queued ({job})", await Refused(rig, $"MEDIA OPTIMISE {grey}"));
        // Another codec is another version.
        await Queue(rig, $"MEDIA OPTIMISE {grey} TO hap");
        await rig.Ok("MEDIA OPTIMISE CANCEL ALL");
    }

    [FfmpegFact]
    public async Task AWorkerKilledMidwayIsStartedAgainAndTheVersionIsMade()
    {
        await using var rig = OptimiseRig.Start(options: OptimiseRig.HeldAtFirstFrame());
        var grey = await Import(rig, Grey(rig));
        await rig.Ok($"MEDIA RATE {grey} 50");
        var (job, _, _) = await Queue(rig, $"MEDIA OPTIMISE {grey}");
        await rig.Until(() => rig.Job(job).FramesDone >= 1, "the first picture");
        await rig.PauseRunningAsync(job);
        using (var worker = Process.GetProcessById(rig.Service.View.Pid!.Value))
            worker.Kill();
        await rig.Until(() => rig.Job(job) is { State: JobStates.Queued, Attempts: 1 }, "the job back in the queue");
        await rig.Ok($"MEDIA OPTIMISE RESUME {job}");
        rig.Clock.Advance(2_000_000_000);
        var ended = await Ended(rig, job);
        Assert.True(ended.State == JobStates.Done, ended.Words);
        Assert.Single(Item(rig, grey).Versions);
    }

    [FfmpegFact]
    public async Task UnderAutoItIsQueuedAsItsRateIsSaidWhenThatComesLast()
    {
        await using var rig = OptimiseRig.Start();
        await rig.Ok("MEDIA RULE MODE AUTO");
        // The list beside it gives this one's rate, so its import is all it waits for.
        var listed = await Import(rig, OverColours.PatternsFolder(), "Listed");
        await rig.Until(() => rig.Service.Jobs.Any(j => j.Media == listed), "the import's job");
        var grey = await Import(rig, Grey(rig));
        Assert.DoesNotContain(rig.Service.Jobs, j => j.Media == grey);
        await rig.Ok($"MEDIA RATE {grey} 50");
        await rig.Until(() => rig.Service.Jobs.Any(j => j.Media == grey), "the rate's job");
        // Another name is nothing new to make.
        await rig.Ok($"SET {grey} name Other");
        await rig.Until(() => rig.Service.Jobs.All(j => JobStates.IsOver(j.State)), "the jobs' ends");
        Assert.Equal([(listed, "hap-q-alpha", JobStates.Done), (grey, "hap-q", JobStates.Done)], rig.Service.Jobs.Select(j => (j.Media, j.To, j.State)));
    }

    /// <summary>The rate is in the file's times: a job made at the old one is of no use, so it records nothing and says why, whether the rate
    /// moved while the worker had the job or while the job waited.</summary>
    [FfmpegFact]
    public async Task ARateThatMovesUnderAJobFailsItAndRecordsNothing()
    {
        await using var rig = OptimiseRig.Start(options: OptimiseRig.HeldAtFirstFrame());
        var made = await Import(rig, Grey(rig), "Made");
        var waits = await Import(rig, Grey(rig, "waits", 4), "Waits");
        await rig.Ok($"MEDIA RATE {made} 50");
        await rig.Ok($"MEDIA RATE {waits} 50");
        var (running, _, _) = await Queue(rig, $"MEDIA OPTIMISE {made}");
        await rig.Until(() => rig.Job(running).FramesDone >= 1, "the first picture");
        await rig.PauseRunningAsync(running);
        var (queued, _, _) = await Queue(rig, $"MEDIA OPTIMISE {waits}");
        await rig.Ok($"MEDIA RATE {made} 25");
        await rig.Ok($"MEDIA RATE {waits} 30000/1001");
        await rig.Ok($"MEDIA OPTIMISE RESUME {running}");
        Assert.Equal((JobStates.Failed, "the rate changed from 50/1 to 25/1 while it was made"), await Ended(rig, running) is { } a ? (a.State, a.Words) : default);
        Assert.Equal((JobStates.Failed, "the rate changed from 50/1 to 30000/1001 while it waited", 0L), await Ended(rig, queued) is { } b ? (b.State, b.Words, b.FramesDone) : default);
        Assert.Empty(Item(rig, made).Versions);
        Assert.Empty(Item(rig, waits).Versions);
        Assert.Empty(Directory.EnumerateFiles(rig.Home.MediaStore, "*.mov"));
        await rig.Until(() => !Directory.EnumerateFiles(Path.Combine(rig.Home.Folder, "optimise", "work")).Any(), "the partial file's end");

        // The rate it has now is another version's, and that one is made.
        var (again, _, _) = await Queue(rig, $"MEDIA OPTIMISE {made}");
        Assert.True((await Ended(rig, again)).State == JobStates.Done, rig.Job(again).Words);
        var version = Assert.Single(Item(rig, made).Versions);
        Assert.Equal("25/1", version.Info.FrameRate);
        // Said again otherwise, the version stays and is not what plays.
        await rig.Ok($"MEDIA RATE {made} 50");
        using var versions = JsonDocument.Parse(await rig.Ok("MEDIA VERSIONS " + made));
        Assert.Equal(("source", $"{version.Id} was made at 25/1, Made is at 50/1: the source plays"),
            (versions.RootElement.GetProperty("playsHere").GetString(), versions.RootElement.GetProperty("why").GetString()));
    }

    [FfmpegFact]
    public async Task PicturesThatChangeWhileAJobWaitsFailIt()
    {
        await using var rig = OptimiseRig.Start(options: OptimiseRig.HeldAtFirstFrame());
        var folder = Grey(rig);
        var first = await Import(rig, Grey(rig, "first", 3), "First");
        var grey = await Import(rig, folder);
        await rig.Ok($"MEDIA RATE {first} 50");
        await rig.Ok($"MEDIA RATE {grey} 50");
        var (running, _, _) = await Queue(rig, $"MEDIA OPTIMISE {first}");
        await rig.Until(() => rig.Job(running).FramesDone >= 1, "the first picture");
        await rig.PauseRunningAsync(running);
        var (queued, _, _) = await Queue(rig, $"MEDIA OPTIMISE {grey}");
        SequenceClips.Picture(Path.Combine(folder, "g_00005.png"), 200);
        await rig.Ok($"MEDIA OPTIMISE CANCEL {running}");
        Assert.Equal((JobStates.Failed, "the pictures are not the ones imported (5, now 6) — import the folder again"), await Ended(rig, queued) is { } b ? (b.State, b.Words) : default);
    }
}
