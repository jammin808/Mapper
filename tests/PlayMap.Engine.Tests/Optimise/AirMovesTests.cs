using PlayMap.Core.Geometry;
using PlayMap.Core.Media.Optimise;
using PlayMap.Core.Model;

namespace PlayMap.Engine.Tests.Optimise;

/// <summary>The optimiser holds back whenever an output shows something that moves, and not only while a playlist plays: a camera, a clip or a
/// moving generator put on an output, on a canvas or on a surface; a still, a colour or a static pattern keeps it at its full speed, and so
/// does anything no output that is on shows.</summary>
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
}
