using PlayMap.Core.Effects;
using PlayMap.Core.Model;
using PlayMap.Engine.Export;
using PlayMap.Engine.Tests.Rendering;
using PlayMap.Render.Effects;

namespace PlayMap.Engine.Tests.Export;

/// <summary>The frozen show an export draws: what is timed from when it was made begins at the first frame, nothing is sent or held back,
/// and an effect a file leaves out is bypassed; what is on the show stays as it is.</summary>
public sealed class ExportRequestTests
{
    private const string Date = """
        /*{ "ISFVSN": "2" }*/
        void main() { gl_FragColor = vec4(vec3(DATE.w / 86400.0), 1.0); }
        """;

    private const string Plain = """
        /*{ "ISFVSN": "2" }*/
        void main() { gl_FragColor = vec4(1.0); }
        """;

    [Fact]
    public void AFrozenShowStartsAtItsFirstFrameSendsNothingAndLeavesOutWhatNoFileHolds()
    {
        var (date, plain) = (ExportShow.Isf("fa000000c1", Date), ExportShow.Isf("fa000000c2", Plain));
        FxSlot[] slots =
        [
            ExportShow.Slot("fx00000001", FxCatalog.AssetKindId(date.Id)), ExportShow.Slot("fx00000002", FxCatalog.AssetKindId(plain.Id)),
            ExportShow.Slot("fx00000003", "ffgl:RM01"), ExportShow.Slot("fx00000004", "fx.invert") with { OriginNs = 9_000_000_000 },
        ];
        var show = HostRig.WithOutputs(HostRig.Screen("op_t", SourceRef.Generator("gn_ramp"), 64, 36) with { Fx = new([.. slots]), LatencyMs = 30 }) with
        {
            FxAssets = [date, plain],
            Generators =
            [
                new("gn_ramp", "Ramp", "pattern.motion", ParamSet.Empty) { OriginNs = 77 },
                new("gn_sparks", "Sparks", "particles.flow", ParamSet.Empty.With("lifeMax", 6.0)) { OriginNs = 77 },
            ],
        };

        var frozen = ExportRequest.Freeze(show, ["op_t"], new HashSet<string>());
        Assert.Equal([true, false, true, false], frozen.Outputs[0].Fx.Slots.Select(s => s.Bypass));
        Assert.All(frozen.Outputs[0].Fx.Slots, s => Assert.Equal(0, s.OriginNs));
        Assert.Equal((0, 0), (frozen.Outputs[0].LatencyMs, frozen.Sends.Length));
        Assert.Equal([0, -6_000_000_000], frozen.Generators.Select(g => g.OriginNs));

        var held = ExportRequest.Freeze(show, ["op_t"], new HashSet<string> { plain.ContentHash });
        Assert.Equal([true, true, true, false], held.Outputs[0].Fx.Slots.Select(s => s.Bypass));
    }

    [Fact]
    public void AFrozenShowFollowsNoTimecode()
    {
        var show = HostRig.WithOutputs(HostRig.Screen("op_t", SourceRef.Playlist("pl_a"), 64, 36)) with
        {
            Timecode = new TimecodeModel { Sources = [new TimecodeSource("tc_house", "House", TimecodeKind.Ltc)] },
            Playlists = [new Playlist("pl_a", "A", [], false, null) { Chase = new TimecodeChase(["tc_house"]) }, new Playlist("pl_b", "B", [], false, null) { Chase = new TimecodeChase([]) }],
        };
        var frozen = ExportRequest.Freeze(show, ["op_t"], new HashSet<string>());
        Assert.All(frozen.Playlists, l => Assert.Null(l.Chase));
        Assert.Empty(frozen.Timecode.Sources);
    }
}
