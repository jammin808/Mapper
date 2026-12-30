using System.Collections.Immutable;
using System.Reflection;
using PlayMap.Core.Content;
using PlayMap.Core.Effects;
using PlayMap.Core.Export;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;

namespace PlayMap.Core.Tests.Export;

/// <summary>What of an output a file holds: every kind of source, generator, effect trait and binding is in, in with a word, or out with its
/// reason, and one the judge does not know is out.</summary>
public sealed class ExportJudgeTests
{
    private const string Clock = "starts its clock with the run; in the show it runs on";
    private const string Sound = "reacts to sound: in a file it is drawn as in silence";
    private const string Trail = "starts with an empty trail";
    private const string Beat = "its beat starts with the run";

    private static readonly ImmutableDictionary<string, ImmutableArray<PlaylistItem>> Nothing = ImmutableDictionary<string, ImmutableArray<PlaylistItem>>.Empty;

    private static MediaItem Media(string id, string name, MediaKind kind) => new(id, name, kind, name, "", 0, MediaInfo.Unknown, []);

    private static Generator Look(string id, string name, string kind) => new(id, name, kind, ParamSet.Empty);

    private static ParamBinding Bound(string source) => new("x", source, 1, 0, BindingCurve.Linear, 0);

    private static FxSlot Slot(string id, string kind) => new(id, kind, id, ParamSet.Empty, false, 1, FxBlend.Normal, 1, 0);

    /// <summary>A show with one of everything and one output, which shows <paramref name="source"/>.</summary>
    private static Project Show(SourceRef source, params Generator[] generators)
    {
        var p = Project.CreateDefault("Show");
        return p with
        {
            Media =
            [
                Media("clip", "Opening.mov", MediaKind.Video), Media("still", "Logo.png", MediaKind.Image), Media("frames", "Titles", MediaKind.ImageSequence),
                Media("song", "Walk-in.wav", MediaKind.Audio), Media("page", "Twitter wall", MediaKind.Web), Media("tube", "Trailer", MediaKind.Embed),
                Media("cam", "camera 1", MediaKind.Stream), Media("odd", "Odd", (MediaKind)99),
            ],
            Playlists =
            [
                new Playlist("pl_1", "Main", [PlaylistItem.For("it_1", SourceRef.Media("clip"), "Opening")], false, null),
                new Playlist("pl_2", "Side", [PlaylistItem.For("it_2", SourceRef.Media("still"), "Logo")], false, null),
            ],
            Generators = [.. p.Generators, .. generators],
            Outputs = [p.Outputs[0] with { Name = "Stage left", Mode = OutputMode.Source, Source = source }],
        };
    }

    private static ExportOutput Judge(Project p, IReadOnlyDictionary<string, ImmutableArray<PlaylistItem>>? playing = null,
        Func<string, FxKind?>? effect = null, Func<string, bool>? quarantined = null) =>
        ExportJudge.Judge(p, p.Outputs[0], playing ?? Nothing, effect ?? (_ => null), quarantined ?? (_ => false));

    private static ImmutableDictionary<string, ImmutableArray<PlaylistItem>> Playing(Project p, string id = "pl_1") => Nothing.Add(id, p.FindPlaylist(id)!.Items);

    private static string[] Said(ExportOutput output) => [.. output.Leaves.Select(l => $"{l.Verdict} {l.Name}: {l.Words}")];

    [Fact]
    public void EveryKindOfSourceIsPlacedAndAnUnknownOneIsOut()
    {
        var expected = new Dictionary<SourceKind, (SourceRef Source, string[] Said, string Refused)>
        {
            [SourceKind.None] = (SourceRef.None, [], "it shows nothing"),
            [SourceKind.Color] = (SourceRef.Solid("#FF0000"), ["In #FF0000: "], ""),
            [SourceKind.Media] = (SourceRef.Media("still"), ["In Logo.png: "], ""),
            [SourceKind.Generator] = (SourceRef.Generator("gn_testcard"), ["In Test card: "], ""),
            [SourceKind.Canvas] = (SourceRef.Canvas("cv_main"), ["In Test card: "], ""),
            [SourceKind.Playlist] = (SourceRef.Playlist("pl_1"), ["Out Main: is a playlist: name it, PLAYLIST pl_1, and it is in the file"], "all it shows is left out: Main is a playlist: name it, PLAYLIST pl_1, and it is in the file"),
            [SourceKind.Live] = (SourceRef.Live("ndi:HALL (cam)"), ["Out ndi:HALL (cam): is live"], "all it shows is left out: ndi:HALL (cam) is live"),
            [SourceKind.Timer] = (SourceRef.Timer("tm_1"), ["Out Stagewatch's timer: is live"], "all it shows is left out: Stagewatch's timer is live"),
        };
        foreach (var kind in Enum.GetValues<SourceKind>())
        {
            var (source, said, refused) = expected[kind];
            var output = Judge(Show(source));
            Assert.Equal(said, Said(output));
            Assert.Equal(refused, output.Refused);
        }
        Assert.Equal(["Out 99:x: is a kind of picture this node does not know"], Said(Judge(Show(new SourceRef((SourceKind)99, "x")))));
        foreach (var kind in new[] { SourceKind.Media, SourceKind.Generator, SourceKind.Canvas, SourceKind.Playlist })
            Assert.Equal([$"Out {new SourceRef(kind, "gone")}: is not in the show"], Said(Judge(Show(new SourceRef(kind, "gone")))));
    }

    [Fact]
    public void EveryKindOfMediaIsPlacedAndWhatIsLiveIsOut()
    {
        var expected = new Dictionary<MediaKind, string>
        {
            [MediaKind.Video] = "Word Opening.mov: " + Clock,
            [MediaKind.ImageSequence] = "Word Titles: " + Clock,
            [MediaKind.Image] = "In Logo.png: ",
            [MediaKind.Audio] = "Out Walk-in.wav: has no picture",
            [MediaKind.Web] = "Out Twitter wall: is live",
            [MediaKind.Embed] = "Out Trailer: is live",
            [MediaKind.Stream] = "Out camera 1: is live",
            [(MediaKind)99] = "Out Odd: is a kind of media this node does not know",
        };
        foreach (var item in Show(SourceRef.None).Media)
            Assert.Equal([expected[item.Kind]], Said(Judge(Show(SourceRef.Media(item.Id)))));
        Assert.All(Enum.GetValues<MediaKind>(), kind => Assert.True(expected.ContainsKey(kind), $"{kind} is not placed"));
    }

    [Fact]
    public void EveryGeneratorKindIsInAndOneThisNodeDoesNotHaveIsOut()
    {
        // A new kind stays out of files until somebody has seen that its picture there is the air's, and writes it in the judge's list.
        Assert.Equal(GeneratorCatalog.All.Select(k => k.Id).Order(StringComparer.Ordinal), ExportJudge.Generators.Order(StringComparer.Ordinal));
        foreach (var kind in GeneratorCatalog.All)
        {
            var output = Judge(Show(SourceRef.Generator("gn"), Look("gn", "Look", kind.Id)));
            var moves = kind.Animated && kind.Param("animate") is null;
            Assert.Equal([moves ? "Word Look: " + Clock : "In Look: "], Said(output));
            Assert.Equal(moves, output.Moves);
        }
        Assert.Equal(["Out Look: is a fractal.next, which this node does not have"], Said(Judge(Show(SourceRef.Generator("gn"), Look("gn", "Look", "fractal.next")))));
    }

    [Fact]
    public void AGeneratorThatListensHearsNothingAndOneBornFromAPictureStartsEmpty()
    {
        var bars = Look("gn", "Bars", "reactive.scene") with { Params = ParamSet.Empty.With("sound", 0.5) };
        Assert.Equal([$"Word Bars: {Sound}; {Clock}"], Said(Judge(Show(SourceRef.Generator("gn"), bars))));

        var born = Look("gn", "Sparks", ParticleFlowSettings.ImageKindId) with
        {
            Inputs = ImmutableSortedDictionary<string, SourceRef>.Empty.Add("source", SourceRef.Media("cam")),
        };
        var output = Judge(Show(SourceRef.Generator("gn"), born));
        Assert.Equal([$"Word Sparks: {Trail}; {Clock}", "Out camera 1: is live"], Said(output));
        // The camera it reads is black to it; the generator is still a picture of the output's.
        Assert.Equal("", output.Refused);
        Assert.False(output.Leaves[1].Picture);
    }

    [Fact]
    public void TheClassOfAGeneratorIsTheOneItsViewTells()
    {
        var flow = Look("gn", "Sparks", ParticleFlowSettings.ImageKindId);
        var traits = GeneratorTraits.Of(flow.Kind);
        Assert.Equal(TimeClass.Bounded, ExportJudge.TimeOf(flow, traits, false));
        Assert.Equal(TimeClass.Live, ExportJudge.TimeOf(flow, traits, true));
        var reads = flow with { Inputs = flow.Inputs.Add("source", SourceRef.Media("still")) };
        Assert.Equal(TimeClass.History, ExportJudge.TimeOf(reads, traits, false));

        Assert.False(ExportJudge.Listens(flow, traits));
        Assert.True(ExportJudge.Listens(flow with { Bindings = [Bound("audio:bass")] }, traits));
        Assert.False(ExportJudge.Listens(flow with { Bindings = [Bound("audio:bass") with { Enabled = false }] }, traits));
        var scene = Look("gn", "Bars", "reactive.scene");
        Assert.False(ExportJudge.Listens(scene, GeneratorTraits.Of(scene.Kind)));
        Assert.True(ExportJudge.Listens(scene with { Params = ParamSet.Empty.With("sound", 1) }, GeneratorTraits.Of(scene.Kind)));
    }

    [Theory]
    [InlineData("audio:bass", Sound)]
    [InlineData("beat", Beat)]
    [InlineData("bar:pulse", Beat)]
    [InlineData("bpm", Beat)]
    [InlineData("lfo:sine/4b", Beat)]
    [InlineData("lfo:sine/4", Clock)]
    [InlineData("sting", "one of its bindings reads 'sting', which this node does not know")]
    public void EveryBindingIsReadWhereverItSits(string source, string words)
    {
        var p = Show(SourceRef.Canvas("cv_main"));
        var layer = p.Canvases[0].Layers[0] with { Name = "Backdrop", Bindings = [Bound(source)] };
        var onLayer = p with { Canvases = [p.Canvases[0] with { Layers = [layer] }] };
        var output = Judge(onLayer);
        Assert.Equal(["Word Backdrop: " + words, "In Test card: "], Said(output));
        Assert.False(output.Leaves[0].Picture);
        Assert.True(output.Moves);
        // Switched off it drives nothing.
        Assert.Equal(["In Test card: "], Said(Judge(onLayer with { Canvases = [p.Canvases[0] with { Layers = [layer with { Bindings = [Bound(source) with { Enabled = false }] }] }] })));

        var card = Look("gn", "Card", "pattern.testcard") with { Bindings = [Bound(source)] };
        Assert.Equal(["Word Card: " + words], Said(Judge(Show(SourceRef.Generator("gn"), card))));
    }

    [Fact]
    public void ATempoFollowedByEarIsSaidOnWhatIsBoundToTheBeat()
    {
        var card = Look("gn", "Card", "pattern.testcard") with { Bindings = [Bound("beat")] };
        var p = Show(SourceRef.Generator("gn"), card) with { Tempo = TempoSettings.Default with { Source = "detect" } };
        Assert.Equal(["Word Card: the tempo is followed by ear on the air: a file keeps the show's own"], Said(Judge(p)));
        // Nothing bound to the beat, nothing to say.
        Assert.Equal(["In Test card: "], Said(Judge(p with { Outputs = [p.Outputs[0] with { Source = SourceRef.Generator("gn_testcard") }] })));
    }

    [Fact]
    public void EveryTraitOfAnEffectIsPlaced()
    {
        var expected = new Dictionary<string, (ExportVerdict Verdict, string Words)>
        {
            [nameof(FxTraits.HistoryDependent)] = (ExportVerdict.Word, Trail),
            [nameof(FxTraits.ReadsAudio)] = (ExportVerdict.Word, Sound),
            [nameof(FxTraits.GeometryAware)] = (ExportVerdict.In, ""),
            [nameof(FxTraits.NativeCode)] = (ExportVerdict.Out, "runs a plug-in's own code: it is passed over"),
            [nameof(FxTraits.MayFlash)] = (ExportVerdict.In, ""),
            [nameof(FxTraits.ReadsWallClock)] = (ExportVerdict.Out, "reads the time of day: it is passed over"),
        };
        var p = Show(SourceRef.Media("still"));
        p = p with { Outputs = [p.Outputs[0] with { Fx = new FxChain([Slot("Glow", "isf:x")]) }] };
        var plain = FxKinds.FromIsf("isf:x", FxFormat.Isf, "Glow", "blur", "", IsfParser.Parse("void main() { gl_FragColor = vec4(1.0); }"));
        foreach (var trait in typeof(FxTraits).GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(t => t.PropertyType == typeof(bool)))
        {
            object traits = default(FxTraits);
            trait.SetValue(traits, true);
            var leaf = Judge(p, effect: _ => plain with { Traits = (FxTraits)traits }).Leaves.Single(l => l.Name == "Glow");
            Assert.Equal(expected[trait.Name], (leaf.Verdict, leaf.Words));
            Assert.False(leaf.Picture);
        }
    }

    [Fact]
    public void DateIsFoundInAnEffectsOwnSource()
    {
        var p = Show(SourceRef.Media("still"));
        p = p with { Outputs = [p.Outputs[0] with { Fx = new FxChain([Slot("Clock", "isf:clock")]) }] };
        FxKind Kind(string body) => FxKinds.FromIsf("isf:clock", FxFormat.Isf, "Clock", "text", "", IsfParser.Parse(body));

        var output = Judge(p, effect: _ => Kind("void main() { gl_FragColor = vec4(fract(DATE.w)); }"));
        Assert.Equal(["Out Clock: reads the time of day: it is passed over", "In Logo.png: "], Said(output));
        Assert.Equal("", output.Refused);
        // Passed over, it moves nothing.
        Assert.False(output.Moves);
        Assert.Equal(["Word Clock: " + Clock, "In Logo.png: "], Said(Judge(p, effect: _ => Kind("void main() { gl_FragColor = vec4(TIME); }"))));
    }

    [Fact]
    public void AnEffectInQuarantineOrOfNoKindIsPassedOverAsOnTheAirAndOneThatDrawsNothingIsNotSaid()
    {
        var p = Show(SourceRef.Media("still"));
        p = p with
        {
            Outputs = [p.Outputs[0] with { Fx = new FxChain([Slot("Melt", "isf:melt"), Slot("Lost", "isf:lost"), Slot("Off", "isf:lost") with { Bypass = true }, Slot("Zero", "isf:lost") with { Mix = 0 }]) }],
        };
        var melt = FxKinds.FromIsf("isf:melt", FxFormat.Isf, "Melt", "blur", "", IsfParser.Parse("void main() { gl_FragColor = vec4(TIME); }"));

        var output = Judge(p, effect: id => id == "isf:melt" ? melt : null, quarantined: id => id == "isf:melt");
        Assert.Equal(
            ["Out Melt: is in quarantine on this node: it is passed over, as on the air", "Out Lost: is an effect this node does not have: it is passed over, as on the air", "In Logo.png: "],
            Said(output));
        Assert.False(output.Moves);
    }

    [Fact]
    public void ThePlaylistsOfTheRunAreFollowedAndAnyOtherIsOutByName()
    {
        var p = Show(SourceRef.Playlist("pl_1"));
        var output = Judge(p, Playing(p));
        // An item's clip starts with its item, on the air and in the file.
        Assert.Equal(["In Opening.mov: "], Said(output));
        Assert.True(output.Plays);

        // Beside a layer that is in, the other playlist is black and the file is made.
        var canvas = p.Canvases[0];
        var both = p with { Canvases = [canvas with { Layers = [canvas.Layers[0], canvas.Layers[0] with { Id = "ly_2", Source = SourceRef.Playlist("pl_2") }] }] };
        both = both with { Outputs = [both.Outputs[0] with { Source = SourceRef.Canvas(canvas.Id) }] };
        output = Judge(both, Playing(both));
        Assert.Equal(["In Test card: ", "Out Side: is not in this run: nobody can know where it would be"], Said(output));
        Assert.Equal("", output.Refused);
        Assert.False(output.Plays);
    }

    [Fact]
    public void AnItemsRateItsEffectsAndItsOwnClockAreRead()
    {
        var p = Show(SourceRef.Playlist("pl_1"), Look("gn", "Tunnel", "fractal.warp"));
        var glow = FxKinds.FromIsf("isf:glow", FxFormat.Isf, "Glow", "blur", "", IsfParser.Parse("void main() { gl_FragColor = vec4(TIME); }"));
        ExportOutput With(params PlaylistItem[] items) => Judge(p, Nothing.Add("pl_1", [.. items]), _ => glow);

        var clip = PlaylistItem.For("it", SourceRef.Media("clip"), "Opening");
        Assert.Equal(["Word Opening: every frame is used; on the air some are dropped", "In Opening.mov: "], Said(With(clip with { Rate = 2 })));
        Assert.Equal(["In Opening.mov: "], Said(With(clip with { Rate = 1.9 })));
        Assert.Equal(["In Logo.png: "], Said(With(clip with { Source = SourceRef.Media("still"), Rate = 4 })));
        // A generator and an effect of an item count from the item, as on the air; an effect set to a time of its own does not.
        Assert.Equal(["In Tunnel: "], Said(With(clip with { Source = SourceRef.Generator("gn") })));
        Assert.Equal(["In Glow: ", "In Logo.png: "], Said(With(clip with { Source = SourceRef.Media("still"), Fx = new FxChain([Slot("Glow", "isf:glow")]) })));
        Assert.Equal(["Word Glow: " + Clock, "In Logo.png: "],
            Said(With(clip with { Source = SourceRef.Media("still"), Fx = new FxChain([Slot("Glow", "isf:glow") with { OriginNs = 5 }]) })));

        Assert.False(With(clip with { Source = SourceRef.Media("still") }).Moves);
        Assert.True(With(clip with { Source = SourceRef.Media("still") }, clip with { Id = "it2", Source = SourceRef.Media("still") }).Moves);
    }

    [Fact]
    public void AProjectorsOutputIsReadThroughTheSurfacesItDraws()
    {
        var p = Show(SourceRef.None);
        Surface On(string id, SourceRef source) => new(id, id, "ms_wall", Transform3.Identity, [], SurfaceContent.Empty with { Source = source }, 1, [], true, false, "#ffffff", []);
        var corner = new Vec2d(0, 0);
        var quad = new PixelQuad("pj_1", corner, corner, corner, corner, null);
        p = p with
        {
            Outputs = [p.Outputs[0] with { Mode = OutputMode.Projector, ProjectorId = "pj_1" }],
            Stage = p.Stage with
            {
                Projectors = [new Projector("pj_1", "Left", Intrinsics.FromThrowRatio(1920, 1080, 1.5, 0, 0.5), LensDistortion.None, Pose.Identity, 0, "#FFFFFF", false, [], SolveLocks.None, 0)],
                Meshes = [new MeshAsset("ms_wall", "Wall", MeshOrigin.Imported, "", "", "", ParamSet.Empty, 8, 12)],
                Surfaces =
                [
                    On("Wall", SourceRef.Media("still")) with { Bindings = [Bound("beat")] }, On("Hidden", SourceRef.Media("cam")) with { Visible = false },
                    On("Clear", SourceRef.Media("cam")) with { Opacity = 0 }, On("Lost", SourceRef.Media("cam")) with { MeshId = "gone" },
                    On("Quad", SourceRef.Solid("#0000FF")) with { MeshId = "", Pixel = quad }, On("Other", SourceRef.Media("cam")) with { MeshId = "", Pixel = quad with { ProjectorId = "pj_2" } },
                ],
            },
        };
        Assert.Equal(["Word Wall: " + Beat, "In Logo.png: ", "In #0000FF: "], Said(Judge(p)));

        var lost = p with { Outputs = [p.Outputs[0] with { ProjectorId = "gone" }] };
        Assert.Equal("it shows nothing", Judge(lost).Refused);
    }

    [Fact]
    public void AnOutputWhoseEverySourceIsOutIsRefusedAndOneThatIsOffIsNot()
    {
        var p = Show(SourceRef.Canvas("cv_main"));
        var layer = p.Canvases[0].Layers[0];
        Project With(params SourceRef[] sources) =>
            p with { Canvases = [p.Canvases[0] with { Layers = [.. sources.Select((s, i) => layer with { Id = "ly_" + i, Source = s })] }] };

        Assert.Equal("all it shows is left out: camera 1 is live; Twitter wall is live", Judge(With(SourceRef.Media("cam"), SourceRef.Media("page"), SourceRef.Media("cam"))).Refused);
        Assert.Equal("", Judge(With(SourceRef.Media("cam"), SourceRef.Media("still"))).Refused);
        Assert.Equal("it shows nothing", Judge(With()).Refused);
        // What is black in the file moves nothing there.
        Assert.False(Judge(With(SourceRef.Media("cam"), SourceRef.Media("still"))).Moves);
    }

    [Fact]
    public void PicturesThatReadEachOtherEnd()
    {
        var a = Look("ga", "A", "effect.sweep") with { Inputs = ImmutableSortedDictionary<string, SourceRef>.Empty.Add("source", SourceRef.Generator("gb")) };
        var b = Look("gb", "B", "effect.sweep") with { Inputs = ImmutableSortedDictionary<string, SourceRef>.Empty.Add("source", SourceRef.Generator("ga")) };
        Assert.Equal(["Word A: " + Clock, "Word B: " + Clock], Said(Judge(Show(SourceRef.Generator("ga"), a, b))));
        // Read by one layer and shown by the next, it is a picture of the output's.
        var read = Show(SourceRef.Canvas("cv_main"), a with { Inputs = a.Inputs.SetItem("source", SourceRef.Media("cam")) });
        var first = read.Canvases[0].Layers[0] with { Source = SourceRef.Generator("ga") };
        read = read with { Canvases = [read.Canvases[0] with { Layers = [first, first with { Id = "ly_2", Source = SourceRef.Media("cam") }] }] };
        Assert.Equal([("A", true), ("camera 1", true)], Judge(read).Leaves.Select(l => (l.Name, l.Picture)));

        var p = Show(SourceRef.Canvas("cv_main"));
        var layers = p.Canvases[0].Layers;
        p = p with { Canvases = [p.Canvases[0] with { Layers = [layers[0], layers[0] with { Id = "ly_2", Source = SourceRef.Canvas("cv_main") }] }] };
        Assert.Equal(["In Test card: "], Said(Judge(p)));

        p = Show(SourceRef.Playlist("pl_1"));
        Assert.Empty(Judge(p, Nothing.Add("pl_1", [PlaylistItem.For("it", SourceRef.Playlist("pl_1"), "Itself")])).Leaves);
    }

    [Fact]
    public void WhatTheShowDoesThatNoFileHoldsIsSaidWhenItDoes()
    {
        var p = Show(SourceRef.Playlist("pl_1"));
        Assert.Empty(ExportJudge.NotInFiles(p, p.Playlists));

        var chased = p.Playlists[0] with { Chase = new TimecodeChase(["tc_1"]) };
        var used = p with
        {
            Playlists = [chased, p.Playlists[1]],
            Control = p.Control with { Bindings = [new ControlBinding("cb_1", "Fader", "MIDI APC40 CC 1 48", "SET sf_1 opacity *", ControlShape.Default, ControlFeedback.Default, true)] },
            Media = [.. p.Media.Select(m => m.Id == "clip" ? m with { Info = m.Info with { AudioCodec = "aac", AudioChannels = 2 } } : m)],
        };
        Assert.Equal(
            ["timecode: Main follows it on the air, and runs on its own in a file", "the grand master on sound: a file has each item at its own volume", "a hand on a control: what it moves in the show stands still in a file"],
            ExportJudge.NotInFiles(used, [chased]).ToArray());
        Assert.Equal(["a hand on a control: what it moves in the show stands still in a file"], ExportJudge.NotInFiles(used, [used.Playlists[1]]).ToArray());
        // Turned down whole, it is as silent on the air.
        var mute = chased with { Chase = null, Items = [.. chased.Items.Select(i => i with { Volume = 0 })] };
        Assert.DoesNotContain(ExportJudge.NotInFiles(used, [mute]), l => l.Contains("sound", StringComparison.Ordinal));
    }
}
