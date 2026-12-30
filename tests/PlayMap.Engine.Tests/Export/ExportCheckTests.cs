using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using PlayMap.Core.Effects;
using PlayMap.Core.Export;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Playback;
using PlayMap.Core.Time;
using PlayMap.Engine.Export;
using PlayMap.Engine.Playback;
using PlayMap.Engine.Tests.Show;
using PlayMap.Render.Effects;

namespace PlayMap.Engine.Tests.Export;

/// <summary>EXPORT CHECK: the runs a playlist would be, what each output's file would hold, and nothing of the show touched.</summary>
public sealed class ExportCheckTests
{
    private const long Second = 1_000_000_000;

    private static MediaItem Media(string id, string name, MediaKind kind, long seconds = 0) =>
        new(id, name, kind, name, "", 0, MediaInfo.Unknown with { DurationNs = seconds * Second }, []);

    private static Output Out(Project p, string id, string name, SourceRef source) => p.Outputs[0] with { Id = id, Name = name, Mode = OutputMode.Source, Source = source };

    /// <summary>Main: a 10 s clip and a held logo of 5 s, then a slide until told. Left shows it, right a camera, centre another playlist.</summary>
    private static Project Show()
    {
        var p = Project.CreateDefault("Export");
        return p with
        {
            Settings = p.Settings with { FrameRate = "25" },
            Media = [Media("clip", "Opening.mov", MediaKind.Video, 10), Media("logo", "Logo.png", MediaKind.Image), Media("cam", "camera 1", MediaKind.Stream)],
            Playlists =
            [
                new Playlist("pl_main", "Main",
                [
                    PlaylistItem.For("it_open", SourceRef.Media("clip"), "Opening") with { Transition = TransitionKind.Fade, TransitionNs = Second },
                    PlaylistItem.For("it_logo", SourceRef.Media("logo"), "Logo") with { DurationNs = 5 * Second, End = EndAction.Hold },
                    PlaylistItem.For("it_slide", SourceRef.Media("logo"), "Slide"),
                ], false, null),
                new Playlist("pl_side", "Side", [PlaylistItem.For("it_side", SourceRef.Media("clip"), "Side clip")], false, null),
                new Playlist("pl_none", "None", [], false, null),
            ],
            Outputs =
            [
                Out(p, "op_left", "Stage left", SourceRef.Playlist("pl_main")), Out(p, "op_right", "Stage right", SourceRef.Media("cam")),
                Out(p, "op_centre", "Centre", SourceRef.Playlist("pl_side")), Out(p, "op_off", "Spare", SourceRef.Playlist("pl_main")) with { Enabled = false },
            ],
        };
    }

    private static async Task<JsonElement> Check(ShowRig rig, string line) => JsonDocument.Parse(await rig.Ok(line)).RootElement.Clone();

    private static string[] Words(JsonElement array) => [.. array.EnumerateArray().Select(e => e.ValueKind == JsonValueKind.String ? e.GetString()! : e.GetProperty("words").GetString()!)];

    [Fact]
    public async Task APlaylistIsAnsweredAsItsRunsAndItsOutputs()
    {
        await using var rig = new ShowRig(Show());
        var check = await Check(rig, "EXPORT CHECK main");

        Assert.Equal("pl_main", check.GetProperty("playlist").GetString());
        Assert.Equal("25", check.GetProperty("rate").GetString());
        var runs = check.GetProperty("runs");
        Assert.Equal(2, runs.GetArrayLength());
        Assert.Equal("it_open", runs[0].GetProperty("from").GetString());
        Assert.Equal(["it_open", "it_logo"], runs[0].GetProperty("items").EnumerateArray().Select(i => i.GetString()));
        Assert.Equal((15.0, 375L, "holds"), (runs[0].GetProperty("seconds").GetDouble(), runs[0].GetProperty("frames").GetInt64(), runs[0].GetProperty("ends").GetString()));
        Assert.Equal("holds Logo's last picture; it cuts to Opening, for the GO's own fade is in no file", runs[0].GetProperty("words").GetString());
        // A still on which nothing moves needs no length.
        Assert.Equal((10.0, 250L, "told"), (runs[1].GetProperty("seconds").GetDouble(), runs[1].GetProperty("frames").GetInt64(), runs[1].GetProperty("ends").GetString()));

        Assert.Equal(["", "all it shows is left out: camera 1 is live", "all it shows is left out: Side is not in this run: nobody can know where it would be", "it is off"],
            check.GetProperty("outputs").EnumerateArray().Select(o => o.GetProperty("refused").GetString()));
        Assert.Equal(["camera 1 is live"], Words(check.GetProperty("outputs")[1].GetProperty("notes")));
        Assert.Empty(check.GetProperty("notInFiles").EnumerateArray());
        Assert.Contains("1 of 4 outputs", (await rig.Run("EXPORT CHECK pl_main")).Effect, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnItemUntilToldOnWhichSomethingMovesNeedsSeconds()
    {
        var p = Show();
        await using var rig = new ShowRig(p with { Outputs = [p.Outputs[0] with { Source = SourceRef.Canvas("cv_main") }], Canvases = [Under(p, SourceRef.Media("clip"))] });
        var slide = (await Check(rig, "EXPORT CHECK pl_main")).GetProperty("runs")[1];
        Assert.Equal((JsonValueKind.Null, JsonValueKind.Null), (slide.GetProperty("seconds").ValueKind, slide.GetProperty("frames").ValueKind));
        Assert.Equal("Slide plays until told: say SECONDS", slide.GetProperty("words").GetString());

        // Nor is it called still where no output shows it.
        await using var dark = new ShowRig(p with { Outputs = [p.Outputs[1]] });
        Assert.Equal(JsonValueKind.Null, (await Check(dark, "EXPORT CHECK pl_main")).GetProperty("runs")[1].GetProperty("seconds").ValueKind);

        static Canvas Under(Project p, SourceRef under)
        {
            var layer = p.Canvases[0].Layers[0];
            return p.Canvases[0] with { Layers = [layer with { Source = under }, layer with { Id = "ly_2", Source = SourceRef.Playlist("pl_main") }] };
        }
    }

    [Fact]
    public async Task ARunThatIsAllLeftOutOnAnOutputIsNamedInThatRun()
    {
        var p = Show();
        var main = p.Playlists[0];
        await using var rig = new ShowRig(p with { Playlists = [main with { Items = main.Items.SetItem(2, main.Items[2] with { Source = SourceRef.Media("cam") }) }] });
        var check = await Check(rig, "EXPORT CHECK pl_main");
        Assert.Equal("", check.GetProperty("outputs")[0].GetProperty("refused").GetString());
        Assert.Empty(check.GetProperty("runs")[0].GetProperty("without").EnumerateArray());
        Assert.Equal(["all it shows is left out: camera 1 is live"], Words(check.GetProperty("runs")[1].GetProperty("without")));
        // A note names the runs it is of.
        var note = Assert.Single(check.GetProperty("outputs")[0].GetProperty("notes").EnumerateArray());
        Assert.Equal(["it_slide"], note.GetProperty("runs").EnumerateArray().Select(r => r.GetString()));
    }

    /// <summary>What plays until told has the length before it is alone on the air, to which its SECONDS are added.</summary>
    [Fact]
    public async Task ARunUntilToldSaysWhatPlaysBeforeIt()
    {
        var p = Show();
        var main = p.Playlists[0];
        await using var rig = new ShowRig(p with { Playlists = [main with { Items = main.Items.SetItem(1, main.Items[1] with { End = EndAction.Next }) }] });
        var run = Assert.Single((await Check(rig, "EXPORT CHECK pl_main")).GetProperty("runs").EnumerateArray());
        Assert.Equal(("told", 15.0, 25.0), (run.GetProperty("ends").GetString(), run.GetProperty("lead").GetDouble(), run.GetProperty("seconds").GetDouble()));
        Assert.Equal(0, (await Check(rig, "EXPORT CHECK")).GetProperty("runs")[0].GetProperty("lead").GetDouble());
    }

    /// <summary>A GO starts its own playlist: another of its sync group is not in the run.</summary>
    [Fact]
    public async Task APlaylistOfTheSameSyncGroupIsNotInTheRun()
    {
        var p = Show();
        await using var rig = new ShowRig(p with { Playlists = [.. p.Playlists.Select(l => l with { SyncGroup = "wall" })] });
        Assert.Equal("all it shows is left out: Side is not in this run: nobody can know where it would be",
            (await Check(rig, "EXPORT CHECK pl_main")).GetProperty("outputs")[2].GetProperty("refused").GetString());
    }

    [Fact]
    public async Task WithNoPlaylistTheOutputsAreReadAsTheyStand()
    {
        await using var rig = new ShowRig(Show());
        var check = await Check(rig, "EXPORT CHECK");
        Assert.Equal(JsonValueKind.Null, check.GetProperty("playlist").ValueKind);
        var run = check.GetProperty("runs")[0];
        Assert.Equal((60.0, 1500L), (run.GetProperty("seconds").GetDouble(), run.GetProperty("frames").GetInt64()));
        Assert.Equal("all it shows is left out: Main is a playlist: name it, PLAYLIST pl_main, and it is in the file", check.GetProperty("outputs")[0].GetProperty("refused").GetString());
    }

    [Fact]
    public async Task WhatThisNodeKeepsInQuarantineIsNamed()
    {
        const string source = "void main() { gl_FragColor = vec4(1.0); }";
        var hash = FxCatalog.ContentHash(source, null);
        var p = Show();
        var slot = new FxSlot("fx_1", FxCatalog.AssetKindId("fa00000001"), "Melt", ParamSet.Empty, false, 1, FxBlend.Normal, 1, 0);
        await using var rig = new ShowRig(p with
        {
            FxAssets = [new FxAsset("fa00000001", "Melt", FxFormat.Isf, "", hash) { Source = source }],
            Outputs = [p.Outputs[0] with { Fx = new FxChain([slot]) }],
        });
        var notes = (await Check(rig, "EXPORT CHECK pl_main")).GetProperty("outputs")[0].GetProperty("notes");
        Assert.Empty(notes.EnumerateArray());

        Assert.True(rig.Engine.Services.Quarantine.Add(new QuarantineEntry(hash, "Melt", QuarantineReason.GpuTime, "too slow", 1, "test")).Applied);
        notes = (await Check(rig, "EXPORT CHECK pl_main")).GetProperty("outputs")[0].GetProperty("notes");
        Assert.Equal(["Melt is in quarantine on this node: it is passed over, as on the air"], Words(notes));
        Assert.True(notes[0].GetProperty("out").GetBoolean());
    }

    /// <summary>Which of a playlist's runs has a sound is said, and what of the air's sound no file has.</summary>
    [Fact]
    public async Task ARunsSoundIsSaidWithWhatNoFileHasOfIt()
    {
        var p = Show();
        await using var rig = new ShowRig(p with { Media = p.Media.SetItem(0, p.Media[0] with { Info = p.Media[0].Info with { AudioChannels = 2, AudioCodec = "aac" } }) });
        var check = await Check(rig, "EXPORT CHECK pl_main");
        Assert.Equal([true, false], check.GetProperty("runs").EnumerateArray().Select(r => r.GetProperty("sound").GetBoolean()));
        Assert.Equal(["the grand master on sound: a file has each item at its own volume"], Words(check.GetProperty("notInFiles")));
        check = await Check(rig, "EXPORT CHECK");
        Assert.False(check.GetProperty("runs")[0].GetProperty("sound").GetBoolean());
        Assert.Empty(Words(check.GetProperty("notInFiles")));
    }

    /// <summary>The kinds of file a line can ask for, each with what this node lacks for it.</summary>
    [Fact]
    public void TheKindsOfFileAreSaidWithWhatTheNodeLacksForThem()
    {
        using var doc = JsonDocument.Parse(ExportReport.Check(Show(), null, ImmutableHashSet<string>.Empty, [], f => f == ExportFormat.Av1 ? "no encoder" : "").Json);
        Assert.Equal([("hap-q", ""), ("av1", "no encoder")],
            doc.RootElement.GetProperty("formats").EnumerateArray().Select(f => (f.GetProperty("id").GetString()!, f.GetProperty("refused").GetString()!)));
    }

    [Fact]
    public async Task WhatIsOnTheAirOverTheShowIsSaidWhileItIs()
    {
        await using var rig = new ShowRig(Show());
        foreach (var line in new[] { "BLACKOUT ON", "FREEZE ON", "PATTERN pattern.grid", "IDENTIFY ALL 5" })
            await rig.Ok(line);
        Assert.Equal(["blackout: on the air now", "freeze: on the air now", "a test pattern: on the air now", "identify: on the air now"],
            Words((await Check(rig, "EXPORT CHECK")).GetProperty("notInFiles")));
        rig.Advance(6000);
        Assert.DoesNotContain("identify: on the air now", Words((await Check(rig, "EXPORT CHECK")).GetProperty("notInFiles")));
    }

    [Fact]
    public async Task CheckChangesNothing()
    {
        await using var rig = new ShowRig(Show());
        await rig.Ok("PLAYLIST GO pl_main #1");
        await rig.Ticked();
        var before = (rig.Engine.Store.Current.Revision, rig.Engine.Snapshot.Playback.Revision, rig.Engine.Air, State: rig.State().GetRawText(), rig.Engine.Journal.Recent(1)[0].AtUnixMs, Rows: rig.Engine.Journal.Recent(500).Count);
        var project = rig.Engine.Store.Project;
        foreach (var line in new[] { "EXPORT CHECK", "EXPORT CHECK pl_main", "EXPORT CHECK Main" })
            await rig.Ok(line, ShowRig.Remote);
        Assert.Same(project, rig.Engine.Store.Project);
        Assert.Equal(before, (rig.Engine.Store.Current.Revision, rig.Engine.Snapshot.Playback.Revision, rig.Engine.Air, rig.State().GetRawText(), rig.Engine.Journal.Recent(1)[0].AtUnixMs, rig.Engine.Journal.Recent(500).Count));
    }

    [Fact]
    public async Task APlaylistThatIsNotThereAnEmptyOneAndAWordTooManyAreRefused()
    {
        await using var rig = new ShowRig(Show());
        Assert.Equal("no playlist 'Encore'", await rig.Refused("EXPORT CHECK Encore"));
        Assert.Equal("None has no items", await rig.Refused("EXPORT CHECK None"));
        Assert.Equal("syntax: EXPORT CHECK [<playlist>]", await rig.Refused("EXPORT CHECK Main now"));
        Assert.Equal("", (await Check(rig, "EXPORT CHECK Main")).GetProperty("outputs")[0].GetProperty("refused").GetString());
    }

    /// <summary>At every frame of a file the item heard is the one the lanes, moved on once a frame as the file's are, show: the next one from its
    /// transition's opening, whatever its length and those around it. A run ends where the lanes wait, turn black or begin again.</summary>
    [Fact]
    public void WhatIsHeardAtEveryFrameIsWhatTheLanesShow()
    {
        var random = new Pcg32(20);
        var ends = new Dictionary<RunEnd, int>();
        var overlapped = 0;
        for (var round = 0; round < 500; round++)
        {
            long[] lengths = [.. Enumerable.Range(0, 2 + (int)(random.NextUInt() % 5)).Select(_ => 5_000_000L * (1 + random.NextUInt() % (random.NextUInt() % 3 == 0 ? 20 : 400)))];
            var rate = new[] { FrameRate.Fps25, FrameRate.Fps5994, FrameRate.Fps24 }[random.NextUInt() % 3];
            PlaylistItem Item(int i) => PlaylistItem.For($"i{i}", SourceRef.Media($"md_{i}"), $"i{i}") with
            {
                Transition = (TransitionKind)(random.NextUInt() % 3), TransitionNs = 10_000_000L * (random.NextUInt() % 300),
                Rate = new[] { 1, 0.5, 2 }[random.NextUInt() % 3],
                End = i == lengths.Length - 1 ? new[] { EndAction.Hold, EndAction.Stop, EndAction.Next }[random.NextUInt() % 3] : EndAction.Next,
            };
            var list = new Playlist("pl_1", "Main", [.. lengths.Select((_, i) => Item(i))], random.NextUInt() % 2 == 0, null);
            long Length(string id) => lengths[int.Parse(id.AsSpan(3), CultureInfo.InvariantCulture)];
            var project = Project.CreateDefault("p") with
            {
                Playlists = [list],
                Media = [.. lengths.Select((length, i) => new MediaItem($"md_{i}", $"i{i}", MediaKind.Video, $"i{i}", "", 0, MediaInfo.Unknown with { DurationNs = length, AudioChannels = 2 }, []))],
            };
            var run = ExportPlan.Run(list, 0, rate, Length);
            ends[run.End] = ends.GetValueOrDefault(run.End) + 1;
            overlapped += run.Items.Zip(run.Items.Skip(1)).Any(p => p.Second.ShowsNs <= p.First.FromNs && p.First.FromNs > 0) ? 1 : 0;
            var frames = ExportPlan.Frames(run, rate, 0);
            var sounds = ExportPlan.Sound(project, run, rate.TimeOf(frames), m => m.Name);
            var lanes = new PlaybackLanes(Length);
            lanes.Reconcile(project);
            lanes.Cue(list, 0, 0);
            Assert.True(lanes.Go(list, 0, 0).Ok);
            string At(long k)
            {
                var (now, lane) = (rate.TimeOf(k), lanes.Lane(list.Id)!);
                var (shown, clip) = lane.NextItemId is not null && now >= lane.NextShowsAtNs ? (lane.NextItemId, lane.NextClip) : (lane.ItemId, lane.Clip);
                // Black before it plays, and its last picture once it is over.
                return shown is not null && clip.State == TransportState.Playing && now >= clip.Anchor.LeaderNs && now < clip.Anchor.LeaderAt(clip.OutNs) ? shown : "";
            }
            for (long k = 0; k < frames; k++)
            {
                if (k > 0)
                    lanes.Tick(project, rate.TimeOf(k));
                var now = rate.TimeOf(k);
                var heard = string.Concat(sounds.Where(s => s.FromNs <= now && now < s.UntilNs).Select(s => s.File));
                Assert.True(heard == At(k), $"round {round}, frame {k} of {frames} at {rate}: '{heard}' is heard and '{At(k)}' shows");
            }
            var last = lanes.Lane(list.Id)!;
            Assert.Equal(run.End == RunEnd.Black, last.IsIdle);
        }
        Assert.True(ends.Count == 3 && ends.Values.All(n => n > 30) && overlapped > 10, $"{string.Join(", ", ends)}; {overlapped} short");
    }

    /// <summary>A run's items start where the playlist's own lanes put them, through cuts, fades, a goto, a rate and a loop.</summary>
    [Fact]
    public void ARunIsWhatTheLanesPlay()
    {
        static PlaylistItem Clip(string id, TransitionKind transition, double rate = 1, EndAction end = EndAction.Next, string? to = null) =>
            PlaylistItem.For(id, SourceRef.Media("md_" + id), id) with { Transition = transition, TransitionNs = 1_500_000_000, Rate = rate, End = end, GotoItemId = to };
        var list = new Playlist("pl_1", "Main",
        [
            Clip("a", TransitionKind.Fade), Clip("b", TransitionKind.Fade, 1.5), Clip("c", TransitionKind.Dip, end: EndAction.Goto, to: "e"), Clip("d", TransitionKind.Cut),
            Clip("e", TransitionKind.Fade) with { InNs = Second, OutNs = 3 * Second }, Clip("f", TransitionKind.Dip, 0.5),
        ], true, null);
        static long Length(string id) => 4 * Second;
        var run = ExportPlan.Run(list, 0, FrameRate.Fps60, Length);
        Assert.Equal(["a", "b", "c", "e", "f"], run.Items.Select(i => i.Item.Id));

        const long go = 7 * Second;
        var project = Project.CreateDefault("p") with { Playlists = [list] };
        var lanes = new PlaybackLanes(Length);
        lanes.Reconcile(project);
        Assert.True(lanes.Go(list, 0, go).Ok);
        var switches = run.Items.Skip(1).Select(i => i.FromNs).Append(run.EndNs).ToList();
        for (var i = 0; i < run.Items.Length; i++)
        {
            var lane = lanes.Lane(list.Id)!;
            Assert.Equal(run.Items[i].Item.Id, lane.ItemId);
            Assert.Equal(go + switches[i], lane.SwitchAtLeaderNs);
            lanes.Tick(project, lane.SwitchAtLeaderNs);
        }
        Assert.Equal((RunEnd.Loops, "a", "a"), (run.End, run.LoopsTo!.Id, lanes.Lane(list.Id)!.ItemId));
    }

    /// <summary>What no worker could make is said of the output before anybody presses, and refused in the same words.</summary>
    [Theory]
    [InlineData(1920, 1081, "25", "AV1 needs even sides, and this picture is 1920 × 1081: make it as HAP Q")]
    [InlineData(1920, 8706, "25", "AV1 is made of at most 16384 × 8704, and this picture is 1920 × 8706: make it as HAP Q")]
    [InlineData(16386, 1080, "25", "AV1 is made of at most 16384 × 8704, and this picture is 16386 × 1080: make it as HAP Q")]
    [InlineData(1920, 1080, "300", "AV1 is made at up to 240 frames a second, and the outputs run at 300: make it as HAP Q")]
    [InlineData(16384, 8704, "240", "")]
    [InlineData(64, 48, "25", "")]
    public async Task AnOutputNamesTheKindItHasNoFileOf(int width, int height, string rate, string why)
    {
        var p = Show();
        p = p with { Settings = p.Settings with { FrameRate = rate }, Outputs = [p.Outputs[0] with { Width = width, Height = height }] };
        var folder = Directory.CreateTempSubdirectory("playmap-check-");
        try
        {
            await using var service = new ExportService(NullLogger.Instance, new ExportOptions { NoAv1 = () => "" });
            await using var rig = new ShowRig(p, s => s with { Export = service, ProjectFolder = folder.FullName });
            var output = (await Check(rig, "EXPORT CHECK pl_main")).GetProperty("outputs")[0];
            Assert.Equal(why.Length == 0 ? [] : [("av1", why)],
                output.GetProperty("formats").EnumerateArray().Select(f => (f.GetProperty("id").GetString()!, f.GetProperty("refused").GetString()!)));
            // The file as HAP Q is refused nothing for its size.
            Assert.Equal("", output.GetProperty("refused").GetString());
            const string Line = "EXPORT OUTPUT op_left PLAYLIST pl_main TO av1";
            if (why.Length > 0)
                Assert.Equal("Stage left: " + why, await rig.Refused(Line));
            else
                Assert.True((await rig.Run(Line)).Ok);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
