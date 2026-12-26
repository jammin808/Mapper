using System.Text.Json;
using PlayMap.Core.Bus;
using PlayMap.Core.Media;
using PlayMap.Core.Model;
using PlayMap.Core.Preflight;
using PlayMap.Core.Time;
using PlayMap.Core.Wire;
using PlayMap.Engine.Optimise;
using PlayMap.Engine.Tests.Show;
using HostRig = PlayMap.Engine.Tests.Rendering.HostRig;

namespace PlayMap.Engine.Tests.Optimise;

/// <summary>MEDIA RATE on a bare engine: the rate and the duration land as one edit and leave the count of pictures; each refusal has its
/// words; armed, nobody sends it, and in a blind draft it stays there; and every place an item's rate is said reads the item, never a
/// check made before the rate was given.</summary>
public sealed class SequenceRateVerbTests
{
    private static readonly string Hash = "sha256:" + new string('1', 64);

    private static MediaItem Titles(string rate = "", long pictures = 120) => new("md_seq", "Titles", MediaKind.ImageSequence, "/nowhere/titles", Hash, 10,
        MediaInfo.Unknown with { Width = 32, Height = 18, VideoCodec = "png", Container = "sequence", FrameRate = rate, DurationNs = SequenceRate.Default.TimeOf(pictures) }, []);

    private static Project Library(params MediaItem[] items) => ShowRig.OneScreen() with { Media = [.. items] };

    private static MediaInfo Info(ShowRig rig) => rig.Engine.Store.Project.FindMedia("md_seq")!.Info;

    private static async Task<JsonElement> Row(ShowRig rig, string id = "md_seq")
    {
        using var list = JsonDocument.Parse(await rig.Ok("MEDIA LIST"));
        return list.RootElement.EnumerateArray().Single(r => r.GetProperty("id").GetString() == id).Clone();
    }

    [Fact]
    public async Task TheRateAndTheDurationAreOneEditAndOneUndoTakesItBack()
    {
        await using var rig = new ShowRig(Library(Titles()));
        var before = Info(rig);
        var revision = rig.Engine.Store.Current.Revision;
        using (var reply = JsonDocument.Parse(await rig.Ok("MEDIA RATE md_seq 50")))
        {
            var r = reply.RootElement;
            Assert.Equal(("applied", "md_seq", "50/1", 120L, 2400L, "120 pictures at 50/1, 2.40 s"),
                (r.GetProperty("stage").GetString(), r.GetProperty("media").GetString(), r.GetProperty("rate").GetString(),
                    r.GetProperty("frames").GetInt64(), r.GetProperty("durationMs").GetInt64(), r.GetProperty("effect").GetString()));
        }
        Assert.Equal(("50/1", 2_400_000_000L), (Info(rig).FrameRate, Info(rig).DurationNs));
        Assert.Equal(revision + 1, rig.Engine.Store.Current.Revision);
        await rig.Ok("UNDO");
        Assert.Equal(before, Info(rig));

        foreach (var typed in new[] { "50", "29.97", "23.976", "60", "59.94", "1", "240", "119.88", "24", "30000/1001" })
        {
            await rig.Ok("MEDIA RATE md_seq " + typed);
            Assert.Equal(120, SequenceRate.Count(Info(rig)));
        }
        Assert.Equal(("30000/1001", 4_004_000_000L), (Info(rig).FrameRate, Info(rig).DurationNs));
    }

    [Fact]
    public async Task EveryRefusalSaysWhy()
    {
        var clip = Titles() with { Id = "md_clip", Name = "Clip", Kind = MediaKind.Video, Info = MediaInfo.Unknown with { FrameRate = "50/1", DurationNs = 1 } };
        var landing = Titles() with { Id = "md_new", Name = "New", Kind = MediaKind.Video, ContentHash = "", Info = MediaInfo.Unknown };
        var refused = Titles() with { Id = "md_two", Name = "Two", ContentHash = "", Info = MediaInfo.Unknown };
        var unread = Titles() with { Id = "md_unread", Name = "Unread", Info = MediaInfo.Unknown };
        await using var rig = new ShowRig(Library(Titles("50/1"), clip, landing, refused, unread));
        var revision = rig.Engine.Store.Current.Revision;
        foreach (var (line, words) in new[]
        {
            ("MEDIA RATE md_seq", "MEDIA RATE <media> <rate>: 50, 29.97 or 30000/1001"),
            ("MEDIA RATE md_none 50", "no media md_none"),
            ("MEDIA RATE md_clip 50", "Clip is not an image sequence: only pictures are given a rate"),
            ("MEDIA RATE md_new 50", "New is not imported yet — MEDIA LIST says how it stands"),
            ("MEDIA RATE md_two 50", "Two was refused when it was imported, so it has no rate — MEDIA LIST says why; import it again once its pictures are whole"),
            ("MEDIA RATE md_unread 50", "Unread was imported without its pictures being read — import it again"),
            ("MEDIA RATE md_seq 50/1", "Titles is at 50/1 already"),
            ("MEDIA RATE md_seq 47.952", "47.952 is not exact — write 48000/1001"),
            ("MEDIA RATE md_seq 0", "0 is outside 1 to 240 pictures a second"),
            ("MEDIA RATE md_seq 5000", "5000 is outside 1 to 240 pictures a second"),
            ("MEDIA RATE md_seq 50/0", "50/0 is not a rate: write 50, 29.97 or 30000/1001"),
            ("MEDIA RATE md_seq \"\"", "an empty word is not a rate: write 50, 29.97 or 30000/1001"),
        })
            Assert.Equal(words, await rig.Refused(line));
        Assert.Equal(revision, rig.Engine.Store.Current.Revision);
    }

    [Fact]
    public async Task AGenericEditMayNotMoveTheRateAloneAndAnyOtherFieldPasses()
    {
        // An older project's odd rate is no reason to refuse a new name.
        await using var rig = new ShowRig(Library(Titles("twenty-five")));
        Assert.Contains("use MEDIA RATE md_seq", await rig.Refused("SET md_seq info.frameRate \"50/1\""), StringComparison.Ordinal);
        await rig.Ok("SET md_seq name \"Lower third\"");
        Assert.Equal(("Lower third", "twenty-five"), (rig.Engine.Store.Project.FindMedia("md_seq")!.Name, Info(rig).FrameRate));
        await rig.Ok("MEDIA RATE md_seq 25");
        Assert.Equal(("25/1", 120L), (Info(rig).FrameRate, SequenceRate.Count(Info(rig))));
    }

    [Fact]
    public async Task ArmedNobodySendsItAndInADraftItStaysThere()
    {
        await using var rig = new ShowRig(Library(Titles()));
        await rig.Ok("SHOW ARM");
        foreach (var session in new[] { ShowRig.Desk, ShowRig.Remote, ShowRig.Companion, ShowRig.Mcp, ShowRig.Assistant })
        {
            Assert.False((await rig.Run("MEDIA RATE md_seq 50", session)).Ok, session.Transport);
            Assert.Equal("", Info(rig).FrameRate);
        }
        await rig.Ok("SHOW DISARM");
        await rig.Ok("BLIND ON");
        await rig.Ok("MEDIA RATE md_seq 50");
        Assert.Equal("", Info(rig).FrameRate);
        Assert.Equal("50/1", rig.Engine.Snapshot.Draft!.Project.FindMedia("md_seq")!.Info.FrameRate);
        await rig.Ok("BLIND DISCARD");
        // An MCP session's line lands disarmed: the verb is Review, which an assistant's word is enough for at this door.
        await rig.Ok("MEDIA RATE md_seq 60", ShowRig.Mcp);
        Assert.Equal("60/1", Info(rig).FrameRate);
        Assert.Equal(VerbRisk.Review, VerbCatalog.Find("MEDIA RATE")!.Risk);
    }

    [Fact]
    public async Task ItSaysWhenTheShowPlaysIt()
    {
        var project = HostRig.WithOutputs(HostRig.Screen("op_1", SourceRef.Media("md_seq"), 32, 18)) with { Media = [Titles()] };
        await using var rig = new ShowRig(project);
        using (var reply = JsonDocument.Parse(await rig.Ok("MEDIA RATE md_seq 50")))
            Assert.Equal("120 pictures at 50/1, 2.40 s; the show plays it: its picture opens again now", reply.RootElement.GetProperty("effect").GetString());
        // Whether a sequence is showing is not counted in clip decoders, so MEDIA USE does not say that none keeps playing.
        using (var use = JsonDocument.Parse(await rig.Ok("MEDIA USE md_seq SOURCE")))
            Assert.Equal("takes effect when md_seq next opens; an open picture keeps what it plays", use.RootElement.GetProperty("effect").GetString());
    }

    [Fact]
    public async Task TheListSaysTheRateFromTheItemAndNotFromTheCheck()
    {
        var clip = Titles() with { Id = "md_clip", Name = "Clip", Kind = MediaKind.Video };
        var media = new Checked();
        await using var rig = new ShowRig(Library(Titles(), clip), s => s with { Media = media });
        media.Words = Engine.Host.MediaBackend.Checking;
        Assert.Equal(Engine.Host.MediaBackend.Checking, (await Row(rig)).GetProperty("words").GetString());
        media.Words = "ready";
        var row = await Row(rig);
        Assert.Equal((120L, "", "rate not given: plays at 25"), (row.GetProperty("frames").GetInt64(), row.GetProperty("rate").GetString(), row.GetProperty("words").GetString()));
        Assert.Equal(["frames", "rate"], row.EnumerateObject().Select(p => p.Name).TakeLast(2));
        media.Words = "3 pictures missing, first 000121";
        Assert.Equal("3 pictures missing, first 000121; rate not given: plays at 25", (await Row(rig)).GetProperty("words").GetString());
        await rig.Ok("MEDIA RATE md_seq 29.97");
        row = await Row(rig);
        Assert.Equal((120L, "30000/1001", "3 pictures missing, first 000121"), (row.GetProperty("frames").GetInt64(), row.GetProperty("rate").GetString(), row.GetProperty("words").GetString()));
        // A clip's row is what it was.
        row = await Row(rig, "md_clip");
        Assert.Equal("progress", row.EnumerateObject().Last().Name);
        Assert.Equal("3 pictures missing, first 000121", row.GetProperty("words").GetString());
    }

    [Fact]
    public async Task ASequenceTheShowPlaysWithNoRateIsAmberInPreflight()
    {
        var project = HostRig.WithOutputs(HostRig.Screen("op_1", SourceRef.Media("md_seq"), 32, 18)) with { Media = [Titles(), Titles() with { Id = "md_lib" }] };
        await using var rig = new ShowRig(project);
        async Task<IReadOnlyList<PreflightRow>> Rows() => await new OptimisePreflight().RunAsync(new PreflightContext(rig.Engine, PreflightDepth.Quick, false), CancellationToken.None);
        var rows = await Rows();
        Assert.Equal([("optimise.cpu", Light.Green), ("optimise.sequence-rate:md_seq", Light.Amber)], rows.Select(r => (r.Id, r.Light)));
        Assert.Equal(("Titles is 120 pictures · rate not given: plays at 25 — MEDIA RATE md_seq <pictures a second> says the rate it was made at", (string?)null), (rows[1].Note, rows[1].Fix));
        await rig.Ok("MEDIA RATE md_seq 50");
        Assert.Equal(["optimise.cpu"], (await Rows()).Select(r => r.Id));
    }

    /// <summary>A set Patterns finished beside the show after its pictures were imported: its list knows the number a person would have to,
    /// and one whose pictures are not all there says nothing.</summary>
    [Fact]
    public async Task PatternsListBesideThePicturesIsThePreflightsFix()
    {
        var set = Directory.CreateTempSubdirectory("playmap-beside-");
        try
        {
            var pictures = set.CreateSubdirectory("p0001").CreateSubdirectory("32x18").FullName;
            await File.WriteAllBytesAsync(Path.Combine(pictures, "t_00000.png"), new byte[7]);
            await File.WriteAllBytesAsync(Path.Combine(pictures, "t_00001.png"), new byte[9]);
            await File.WriteAllTextAsync(Path.Combine(set.FullName, "patterns-export.json"), """
                { "kind": "patterns lower thirds", "version": 1, "as": "sequence", "rate": "30000/1001",
                  "files": { "p0001/32x18/t_00000.png": 7, "p0001/32x18/t_00001.png": 9 } }
                """);
            var project = HostRig.WithOutputs(HostRig.Screen("op_1", SourceRef.Media("md_seq"), 32, 18)) with { Media = [Titles() with { Location = pictures }] };
            await using var rig = new ShowRig(project);
            async Task<PreflightRow> Row() => (await new OptimisePreflight().RunAsync(new PreflightContext(rig.Engine, PreflightDepth.Quick, false), CancellationToken.None)).Single(r => r.Id == "optimise.sequence-rate:md_seq");
            var row = await Row();
            Assert.Equal(("Titles is 120 pictures · rate not given: plays at 25 — Patterns' list beside its pictures says 30000/1001", "MEDIA RATE md_seq 30000/1001"), (row.Note, row.Fix));
            // The same item, its location written from the folder its project is saved in.
            await rig.Ok("PROJECT SAVE " + WireGrammar.Quote(Path.Combine(set.FullName, "show.playmap")));
            rig.Engine.Store.Apply("relative", p => p with { Media = p.Media.Update("md_seq", m => m with { Location = "p0001/32x18" }) });
            Assert.Equal(row, await Row());
            File.Delete(Path.Combine(pictures, "t_00001.png"));
            Assert.Null((await Row()).Fix);
            await rig.Ok(row.Fix!);
            Assert.Equal("30000/1001", rig.Engine.Store.Project.FindMedia("md_seq")!.Info.FrameRate);
        }
        finally
        {
            set.Delete(recursive: true);
        }
    }

    /// <summary>An import that lands writes the facts it found: a rate said before it would be written over, so none is taken until it has
    /// landed, and one said after stays.</summary>
    [Fact]
    public async Task ARateIsNotTakenBeforeTheImportLandsAndStaysAfter()
    {
        var media = new Checked();
        await using var rig = new ShowRig(Library(), s => s with { Media = media });
        var folder = Directory.CreateTempSubdirectory("playmap-rate-");
        try
        {
            using var reply = JsonDocument.Parse(await rig.Ok("MEDIA IMPORT " + WireGrammar.Quote(folder.FullName) + " Titles"));
            var id = reply.RootElement.GetProperty("id").GetString()!;
            Assert.Equal("Titles is not imported yet — MEDIA LIST says how it stands", await rig.Refused($"MEDIA RATE {id} 50"));
            var info = Titles().Info;
            media.Landing.SetResult(new MediaImport(MediaKind.ImageSequence, info, Hash, 10, "Titles"));
            Assert.True(await ShowRig.Eventually(() => rig.Engine.Store.Project.FindMedia(id)!.ContentHash == Hash));
            await rig.Ok($"MEDIA RATE {id} 50");
            await rig.Ticked();
            Assert.Equal("50/1", rig.Engine.Store.Project.FindMedia(id)!.Info.FrameRate);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    /// <summary>A media edge whose import lands when the test says, and whose every check has the test's words.</summary>
    private sealed class Checked : IMediaBackend
    {
        public string Words { get; set; } = "ready";

        public TaskCompletionSource<MediaImport> Landing { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<MediaImport> ImportAsync(string location, IProgress<double>? progress, CancellationToken ct) => Landing.Task;

        public IVideoSource? Open(MediaItem item) => null;

        public MediaReadiness Readiness(MediaItem item) => new(true, true, true, true, Words);

        public string? PathForHash(string contentHash) => null;
    }
}
