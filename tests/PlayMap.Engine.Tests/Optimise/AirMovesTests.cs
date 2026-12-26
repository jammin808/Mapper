using PlayMap.Core.Geometry;
using PlayMap.Core.Led;
using PlayMap.Core.Media.Optimise;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Playback;

namespace PlayMap.Engine.Tests.Optimise;

/// <summary>The optimiser holds back whenever an output shows something that moves, and not only while a playlist plays: a camera, a clip or a
/// moving generator put on an output, on a canvas or on a surface; a still, a colour or a static pattern keeps it at its full speed, and so
/// does anything no output that is on shows.</summary>
[Collection("render host")]
public sealed class AirMovesTests
{
    private static readonly RectD Whole = new(0, 0, 1920, 1080);

    private static Generator Gen(string id, string kind) => new(id, id, kind, ParamSet.Empty);

    private static MediaItem Media(string id, MediaKind kind) => new(id, id, kind, "/nowhere/" + id, "", 1, MediaInfo.Unknown, []);

    private static Project Base()
    {
        var p = Project.CreateDefault("Air");
        return p with
        {
            Generators = [.. p.Generators, Gen("gn_warp", "fractal.warp"), Gen("gn_checker", "pattern.checker"),
                Gen("gn_rolling", "pattern.checker") with { Params = ParamSet.Empty.With("animate", true) }],
            Media = [Media("md_clip", MediaKind.Video), Media("md_pictures", MediaKind.ImageSequence), Media("md_still", MediaKind.Image)],
        };
    }

    private static Layer On(SourceRef source, bool visible = true) => new("ly_top", "Top", source, Whole, 1, LayerBlend.Normal, visible);

    private static Project Shown(SourceRef source, bool enabled = true)
    {
        var p = Base();
        return p with { Outputs = [p.Outputs[0] with { Mode = OutputMode.Source, Source = source, Enabled = enabled }] };
    }

    private static Project OnCanvas(Layer layer)
    {
        var p = Base();
        return p with { Canvases = [p.Canvases[0] with { Layers = [.. p.Canvases[0].Layers, layer] }] };
    }

    private static async Task<GovernorState> StateOf(Project p)
    {
        await using var rig = OptimiseRig.Start(p, options: OptimiseRig.Options() with { Step = TimeSpan.FromHours(1) });
        rig.Service.StepOnce();
        return rig.Service.View.Governor.State;
    }

    [Theory]
    [InlineData(SourceKind.Live, "in_camera")]
    [InlineData(SourceKind.Media, "md_clip")]
    [InlineData(SourceKind.Media, "md_pictures")]
    [InlineData(SourceKind.Generator, "gn_warp")]
    [InlineData(SourceKind.Generator, "gn_rolling")]
    public async Task WhatMovesOnAnOutputHoldsTheOptimiserBack(SourceKind kind, string id)
    {
        var source = new SourceRef(kind, id);
        Assert.Equal(GovernorState.Trickle, await StateOf(Shown(source)));
        Assert.Equal(GovernorState.Trickle, await StateOf(OnCanvas(On(source))));
        Assert.Equal(GovernorState.Run, await StateOf(Shown(source, enabled: false)));
        Assert.Equal(GovernorState.Run, await StateOf(OnCanvas(On(source, visible: false))));
    }

    [Theory]
    [InlineData(SourceKind.Media, "md_still")]
    [InlineData(SourceKind.Generator, "gn_testcard")]
    [InlineData(SourceKind.Generator, "gn_checker")]
    [InlineData(SourceKind.Color, "#FF0000")]
    public async Task WhatStandsStillDoesNot(SourceKind kind, string id)
    {
        Assert.Equal(GovernorState.Run, await StateOf(Shown(new SourceRef(kind, id))));
        Assert.Equal(GovernorState.Run, await StateOf(OnCanvas(On(new SourceRef(kind, id)))));
    }

    /// <summary>A generator is drawn from the show's time: as a playlist's item it moves on while the playlist is paused, cued or held at its
    /// end, and only what stands still by itself stands still there.</summary>
    [Theory]
    [InlineData("paused")]
    [InlineData("cued")]
    [InlineData("ended")]
    public async Task AGeneratorHeldByItsPlaylistMovesOn(string how)
    {
        foreach (var (id, state) in new[] { ("gn_warp", GovernorState.Trickle), ("gn_checker", GovernorState.Run) })
        {
            var p = Shown(SourceRef.Playlist("pl_1"));
            var item = PlaylistItem.For("it_1", SourceRef.Generator(id), "Look") with { End = EndAction.Hold, DurationNs = how == "ended" ? 1_000_000_000 : 0 };
            await using var rig = OptimiseRig.Start(p with { Playlists = [new Playlist("pl_1", "Looks", [item], false, null)] }, render: how == "ended",
                options: OptimiseRig.Options() with { Step = TimeSpan.FromHours(1) });
            await rig.Ok(how == "cued" ? "PLAYLIST CUE pl_1 #1" : "PLAYLIST GO pl_1");
            if (how == "paused")
                await rig.Ok("VIDEO PAUSE ON pl_1");
            rig.Clock.AdvanceMs(2000);
            var held = how switch { "paused" => TransportState.Paused, "cued" => TransportState.Cued, _ => TransportState.Ended };
            await rig.Until(() => rig.Engine.Playback.Snapshot.Playlists["pl_1"].Clip.State == held, "the held playlist");
            Assert.False(rig.Engine.IsAnimating);
            // Past the wait that follows whatever moved before.
            rig.Service.StepOnce();
            rig.Clock.AdvanceMs(60_000);
            rig.Service.StepOnce();
            Assert.Equal((id, state), (id, rig.Service.View.Governor.State));
        }
    }

    private static SourceRef Warp => SourceRef.Generator("gn_warp");

    private static SourceRef Checker => SourceRef.Generator("gn_checker");

    /// <summary>What else the node puts out, where no output shows it: a panic's safe look, a send, the LEDs it sends.</summary>
    [Theory]
    [InlineData("safe look")]
    [InlineData("source send")]
    [InlineData("canvas send")]
    [InlineData("leds")]
    public async Task WhatMovesWhereNoOutputShowsItHoldsTheOptimiserBack(string where)
    {
        foreach (var (source, state) in new[] { (Warp, GovernorState.Trickle), (Checker, GovernorState.Run) })
        {
            var p = OnCanvas(On(source));
            p = p with { Outputs = [p.Outputs[0] with { Mode = OutputMode.Source, Source = Checker }] };
            p = where switch
            {
                "safe look" => p with { Show = p.Show with { Panic = [new OutputPanicPlan(p.Outputs[0].Id, PanicOutcome.Safe, 0, source)] } },
                "source send" => p with { Sends = [Send("source:" + source.ToString())] },
                "canvas send" => p with { Sends = [Send("canvas:" + p.Canvases[0].Id)] },
                _ => p with { Leds = Strip(source) },
            };
            await using var rig = OptimiseRig.Start(p, options: OptimiseRig.Options() with { Step = TimeSpan.FromHours(1) }, render: where == "leds",
                led: where == "leds" ? new Fleet.RecordingLed() : null);
            rig.Service.StepOnce();
            if (where is "safe look" or "leds")
            {
                Assert.Equal(GovernorState.Run, rig.Service.View.Governor.State);
                await rig.Ok(where == "leds" ? "LED OUTPUT ON" : "PANIC");
                rig.Service.StepOnce();
            }
            Assert.Equal((where, state), (where, rig.Service.View.Governor.State));
        }
    }

    private static VideoSend Send(string tap) => new("sd_1", "Send", SendProtocol.Omt, tap, 64, 36, 0, SendFormat.Auto, true);

    private static LedRig Strip(SourceRef source) => new()
    {
        Fixtures =
        [
            new LedFixture("lf00000001", "Strip", "builtin:rgb", LedSpace.Source, source.ToString(), Transform3.Identity,
                new LedLayout(LedShape.Line, 10, 1, new Vec3d(9, 0, 0), LedStart.TopLeft, false, false, []), null, LedSampling.Point, 0, LedColor.Neutral, true, false, false, "#FF8800", []),
        ],
    };

    private static FxChain Chain(string kind, bool bypass = false, params ParamBinding[] bindings) =>
        FxChain.Empty with { Slots = [new FxSlot("fx_1", kind, "Slot", ParamSet.Empty, bypass, 1, FxBlend.Normal, 1, 0) { Bindings = [.. bindings] }] };

    private static ParamBinding Lfo(string param) => new(param, "lfo:sine/1", 0.5, 0, BindingCurve.Linear, 0);

    /// <summary>Over something still, an effect that reads the frame before, a parameter an LFO drives and a picture a generator reads that
    /// moves; and none of them where it is off.</summary>
    [Fact]
    public async Task WhatMovesOverSomethingStillHoldsTheOptimiserBack()
    {
        Project OnOutput(FxChain chain)
        {
            var p = Shown(Checker);
            return p with { Outputs = [p.Outputs[0] with { Fx = chain }] };
        }
        Project Bound(params ParamBinding[] bindings)
        {
            var p = Shown(Checker);
            return p with { Generators = [.. p.Generators.Select(g => g.Id == "gn_checker" ? g with { Bindings = [.. bindings] } : g)] };
        }
        Project Reading(SourceRef read)
        {
            var p = Shown(SourceRef.Generator("gn_reads"));
            return p with { Generators = [.. p.Generators, Gen("gn_reads", "pattern.checker") with { Inputs = Gen("gn_reads", "pattern.checker").Inputs.Add("source", read) }] };
        }
        (string What, Project Project, GovernorState State)[] shows =
        [
            ("an effect that keeps the frame before", OnOutput(Chain("fx.feedback")), GovernorState.Trickle),
            ("the same, bypassed", OnOutput(Chain("fx.feedback", bypass: true)), GovernorState.Run),
            ("an effect of the picture alone", OnOutput(Chain("fx.invert")), GovernorState.Run),
            ("an effect an LFO drives", OnOutput(Chain("fx.blur", false, Lfo("radius"))), GovernorState.Trickle),
            ("an effect on a canvas's layer", OnCanvas(On(Checker) with { Fx = Chain("fx.feedback") }), GovernorState.Trickle),
            ("a layer an LFO drives", OnCanvas(On(Checker) with { Bindings = [Lfo("opacity")] }), GovernorState.Trickle),
            ("a generator an LFO drives", Bound(Lfo("scale")), GovernorState.Trickle),
            ("the same, off", Bound(Lfo("scale") with { Enabled = false }), GovernorState.Run),
            ("a generator that reads one that moves", Reading(Warp), GovernorState.Trickle),
            ("a generator that reads a still", Reading(Checker), GovernorState.Run),
        ];
        foreach (var (what, project, state) in shows)
            Assert.Equal((what, state), (what, await StateOf(project)));
    }
}
