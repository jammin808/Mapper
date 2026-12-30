using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using PlayMap.Core.Media;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Time;
using PlayMap.Engine.Export;
using PlayMap.Engine.Host;
using PlayMap.Engine.Rendering;
using PlayMap.Engine.Tests.Rendering;
using PlayMap.Media;
using PlayMap.Media.Sources;
using PlayMap.Render.Effects;
using Xunit.Abstractions;

namespace PlayMap.Engine.Tests.Export;

/// <summary>An export's frames are the air's: the engine stepped by hand and a node's own render host draw the same show at the same
/// instants to the same bytes, on every output (on OpenGL 3.30, the context both ask for here). What a frame lacks stops the export by
/// name.</summary>
[Collection("render host")]
public sealed class ExportEngineTests(ITestOutputHelper log)
{
    private static readonly string[] Outputs = ["op_left", "op_right", "op_plain", "op_turned", "op_measured"];

    private static async Task<byte[][]> Frame(ExportEngine engine, long k) => [.. (await engine.FrameAsync(k, CancellationToken.None)).Select(b => (byte[])b.Clone())];

    private static async Task<string> Fails(ExportRequest request)
    {
        var failed = await Assert.ThrowsAsync<ExportException>(async () =>
        {
            await using var engine = await ExportEngine.StartAsync(request, CancellationToken.None);
        });
        return failed.Message;
    }

    /// <summary>The media a node opens, its sources kept so a test can ask each whether it has the frame of an instant.</summary>
    private sealed class Watched : IMediaBackend
    {
        private readonly Dictionary<string, IVideoSource> _open = [];

        public Task<MediaImport> ImportAsync(string location, IProgress<double>? progress, CancellationToken ct) => throw new NotSupportedException();

        public IVideoSource? Open(MediaItem item)
        {
            var source = MediaSources.Open(item);
            lock (_open)
                _open[item.Id] = source;
            return source;
        }

        public bool Has(string id, long at)
        {
            lock (_open)
                return _open.TryGetValue(id, out var s) && s.IsReadyAt(at);
        }

        public MediaReadiness Readiness(MediaItem item) => new(true, true, true, true, "ready");

        public string? PathForHash(string contentHash) => null;
    }

    /// <summary>Every output as the node's air shows it at its clock's instant: read once its sources have the frame of that instant and
    /// until two readings in a row are equal.</summary>
    private static async Task<byte[][]> Air(HostRig rig, Func<bool> has, params string[] outputs)
    {
        byte[][]? last = null;
        var waited = Stopwatch.StartNew();
        while (true)
        {
            var ready = has();
            await rig.Host.FramesAsync(2).WaitAsync(HostRig.Patience);
            var now = new byte[outputs.Length][];
            for (var i = 0; i < now.Length; i++)
                now[i] = await rig.Host.ReadOutputAsync(outputs[i]).WaitAsync(HostRig.Patience) ?? throw new InvalidOperationException($"{outputs[i]} has drawn nothing");
            if (ready && last is not null && now.Zip(last).All(p => p.First.AsSpan().SequenceEqual(p.Second)))
                return now;
            last = ready ? now : null;
            Assert.True(waited.Elapsed < HostRig.Patience, "the air never settled");
        }
    }

    [Host.FfmpegFact]
    public async Task EveryFrameOfEveryOutputIsTheAirsToTheByte()
    {
        using var show = new ExportShow();
        var project = show.Everything();
        var request = ExportShow.Request(project, show.Folder.FullName);
        const int frames = (int)ExportShow.Cut + 5;

        var drawn = new byte[frames][][];
        await using (var engine = await ExportEngine.StartAsync(request, CancellationToken.None))
        {
            for (var k = 0; k < frames; k++)
                drawn[k] = await Frame(engine, k);
        }
        // Each opening frame carries its number: the export's frame k is the clip's.
        Assert.Equal(Enumerable.Range(0, (int)ExportShow.FadeFrom), drawn.Take((int)ExportShow.FadeFrom).Select(f => Clips.IndexIn(f[2], 64)));

        var media = new Watched();
        var clock = new ManualClock();
        await using var node = HostRig.Start(ProjectJson.Deserialize(request.Project), media, clock: clock,
            services: s => s with { Settings = s.Settings with { NodeId = ExportShow.NodeId }, ProjectFolder = show.Folder.FullName });
        await node.Engine.AlignFiles.Settled.WaitAsync(HostRig.Patience);
        await node.Host.Stage!.WhenSettledAsync(node.Engine.Store.Current.Revision).WaitAsync(HostRig.Patience);
        await node.Ok("PLAYLIST GO pl_main");
        var ramps = Stopwatch.StartNew();
        while (!BlendInputs.Of(node.Engine.Store.Project).Equals(node.Host.Stage.BlendInUseFor) || node.Engine.Fx.Pass!.Lane.Pending > 0)
        {
            Assert.True(ramps.Elapsed < HostRig.Patience, "the node never settled");
            await node.Host.FramesAsync(1).WaitAsync(HostRig.Patience);
        }

        var different = new List<string>();
        for (var k = 0; k < frames; k++)
        {
            var at = ExportShow.Rate.TimeOf(k);
            await node.Engine.Lane.RunAsync(() =>
            {
                clock.NowNs = at;
                node.Engine.Playback.Tick(node.Engine.Store.Project, at);
            });
            var air = await Air(node, () => (k >= ExportShow.Alone || media.Has("md_open", at))
                && (k is < (int)ExportShow.FadeFrom or >= (int)ExportShow.Cut || media.Has("md_second", at - ExportShow.Rate.TimeOf(ExportShow.FadeFrom)))
                && media.Has("md_titles", at % (12 * ExportShow.Rate.FrameDurationNs)), Outputs);
            for (var i = 0; i < Outputs.Length; i++)
            {
                var off = Different(drawn[k][i], air[i]);
                if (off > 0)
                    different.Add($"frame {k} of {Outputs[i]}: {off} of {air[i].Length} bytes, by {Most(drawn[k][i], air[i])} at most");
                // The comparison sees a frame's step: the picture after, or before, is another.
                Assert.NotEqual(0, Different(drawn[k == 0 ? 1 : k - 1][i], air[i]));
            }
        }
        foreach (var line in different)
            log.WriteLine(line);
        Assert.Empty(different);

        // One output of the blend asked for by itself is the one of the whole.
        await using (var left = await ExportEngine.StartAsync(ExportShow.Request(project, show.Folder.FullName, "op_left"), CancellationToken.None))
        {
            for (var k = 0; k < frames; k++)
                Assert.Equal(0, Different((await Frame(left, k)).Single(), drawn[k][0]));
        }

        // And a pixel's move of one corner.
        var moved = project with { Outputs = [.. project.Outputs.Select(o => o.Id == "op_turned" ? o with { Warp = ExportShow.Pinned(1) } : o)] };
        await using var other = await ExportEngine.StartAsync(ExportShow.Request(moved, show.Folder.FullName), CancellationToken.None);
        var pinned = await Frame(other, 0);
        Assert.NotEqual(0, Different(pinned[3], drawn[0][3]));
        Assert.Equal(0, Different(pinned[4], drawn[0][4]));
    }

    private static int Different(byte[] a, byte[] b) => a.Zip(b).Count(p => p.First != p.Second) + Math.Abs(a.Length - b.Length);

    private static int Most(byte[] a, byte[] b) => a.Zip(b).Max(p => Math.Abs(p.First - p.Second));

    /// <summary>One output that shows a playlist, with its pictures 64 × 48.</summary>
    private static Project Plays(MediaItem[] media, params PlaylistItem[] items) =>
        HostRig.WithOutputs(HostRig.Screen("op_t", SourceRef.Playlist("pl_main"), 64, 48)) with
        {
            Media = [.. media],
            Playlists = [new Playlist("pl_main", "Main", [.. items], false, null)],
        };

    private static PlaylistItem Colour(string id, string colour) => PlaylistItem.For(id, SourceRef.Solid(colour), id) with { DurationNs = 200_000_000 };

    /// <summary>In a file a playlist that follows timecode runs on its own: the same frames as without it.</summary>
    [Fact]
    public async Task APlaylistThatFollowsTimecodeRunsOnItsOwn()
    {
        var alone = Plays([], Colour("it_a", "#FF0000"), Colour("it_b", "#00FF00"), Colour("it_c", "#0000FF"), Colour("it_d", "#FFFFFF"));
        var chased = alone with
        {
            Timecode = new TimecodeModel { Sources = [new TimecodeSource("tc_house", "House", TimecodeKind.Internal)] },
            Playlists = [alone.Playlists[0] with { Chase = new TimecodeChase(["tc_house"]) }],
        };
        var seen = new List<(int, int, int)[]>();
        foreach (var show in new[] { alone, chased })
        {
            await using var engine = await ExportEngine.StartAsync(ExportShow.Request(show, null), CancellationToken.None);
            var colours = new List<(int, int, int)>();
            foreach (var k in new[] { 0, 4, 5, 10, 14, 15, 19 })
            {
                colours.Add(HostRig.At((await Frame(engine, k))[0], 64, 10, 10));
                // Long enough for an engine's own ticks to run between two frames.
                await Task.Delay(50);
            }
            seen.Add([.. colours]);
        }
        Assert.Equal([(255, 0, 0), (255, 0, 0), (0, 255, 0), (0, 0, 255), (0, 0, 255), (255, 255, 255), (255, 255, 255)], seen[0]);
        Assert.Equal(seen[0], seen[1]);
    }

    /// <summary>Clips whose pictures do not each last until the next: times rounded to the millisecond, a rate that varies, sound that goes
    /// on after the last picture.</summary>
    [Host.FfmpegFact]
    public async Task EveryPictureIsTheAirsWhateverItsTimes()
    {
        const string varies = " -vf select='lt(n\\,30)+not(mod(n\\,5))' -fps_mode vfr";
        var different = new List<string>();
        foreach (var (name, args, rate) in new[]
        {
            ("film.mkv", "-f lavfi -i testsrc2=s=64x48:r=24000/1001:d=2", 60), ("video.mkv", "-f lavfi -i testsrc2=s=64x48:r=60000/1001:d=2", 60),
            ("film.webm", "-f lavfi -i testsrc2=s=64x48:r=24000/1001:d=2", 50), ("varies.mp4", "-f lavfi -i testsrc2=s=64x48:r=60:d=2" + varies, 60),
            ("varies.mkv", "-f lavfi -i testsrc2=s=64x48:r=60:d=2" + varies, 60),
            ("sound.mkv", "-f lavfi -i testsrc2=s=64x48:r=25:d=1 -f lavfi -i sine=d=2 -c:a pcm_s16le", 50),
        })
            different.AddRange(await AgainstTheAir(name, args, rate));
        Assert.Empty(different);
    }

    /// <summary>Pictures that go to the output as they are, with no conversion between: each frame is its own, not the first held.</summary>
    [Host.FfmpegFact]
    public async Task PicturesShownStraightOnAnOutputAreEachTheirOwn()
    {
        using var files = new ExportShow();
        var numbers = new MediaItem("Opening", "Numbers", MediaKind.ImageSequence, files.Numbered("numbers", 30), "", 0,
            MediaInfo.Unknown with { DurationNs = 30 * ExportShow.Rate.FrameDurationNs, Width = 64, Height = 48, FrameRate = "25" }, []);
        var item = Plays([numbers], PlaylistItem.For("it_a", SourceRef.Media("Opening"), "a"));
        foreach (var show in new[] { item, item with { Outputs = [item.Outputs[0] with { Source = SourceRef.Media("Opening") }] } })
        {
            var seen = new List<int>();
            await using (var engine = await ExportEngine.StartAsync(ExportShow.Request(show, null), CancellationToken.None))
            {
                for (var k = 0; k < 20; k++)
                    seen.Add(Clips.IndexIn((await Frame(engine, k))[0], 64));
            }
            Assert.Equal(Enumerable.Range(0, 20), seen);
        }
    }

    /// <summary>A node and an export both hand HAP to the graphics device as its blocks, so a HAP clip is the same to the byte where a mask's
    /// soft edge weighs its colours too: FFmpeg's decoder, which rounds a block's colours its own way, is another by one in many of them.</summary>
    [Host.FfmpegFact]
    public async Task AHapClipUnderASoftMaskIsTheAirsToTheByte()
    {
        const int frames = 8;
        // The numbers above, and below them ramps, whose blocks have colours between their end points.
        const string ramps = "-vf \"format=gbrp,geq=r='if(lt(Y,24),r(X,Y),4*X)':g='if(lt(Y,24),g(X,Y),128+2*X-Y)':b='if(lt(Y,24),b(X,Y),5*Y-X)'\" -c:v hap";
        using var files = new ExportShow();
        var clip = ExportShow.Clip("Opening", files.FromNumbered(files.Numbered("numbers", 25), "ramps.mov", ramps), 1);
        var item = clip with { Info = clip.Info with { VideoCodec = "hap" } };
        var show = HostRig.WithOutputs(HostRig.Screen("op_t", SourceRef.Media("Opening"), 64, 48) with
        {
            Masks = [new Mask("mk_edge", "Edge", BezierPath.Rectangle(0, 0, 1, 0.875), MaskMode.Add, 0.05, false, true)],
        }) with { Media = [item] };
        var drawn = new List<byte[]>();
        await using (var engine = await ExportEngine.StartAsync(ExportShow.Request(show, null), CancellationToken.None))
        {
            for (var k = 0; k < frames; k++)
                drawn.Add((await Frame(engine, k))[0]);
        }
        Assert.Equal(Enumerable.Range(0, frames), drawn.Select(d => Clips.IndexIn(d, 64)));

        await using var media = new MediaBackend(new NodeHome(files.At("node")), NullLogger.Instance);
        var clock = new ManualClock();
        await using var node = HostRig.Start(show, media, clock: clock);
        await node.Host.Stage!.WhenSettledAsync(node.Engine.Store.Current.Revision).WaitAsync(HostRig.Patience);
        for (var k = 0; k < frames; k++)
        {
            clock.NowNs = ExportShow.Rate.TimeOf(k);
            var air = await node.ReadUntil("op_t", px => Clips.IndexIn(px, 64) == k && HostRig.At(px, 64, 32, 30).G > 64);
            Assert.Equal((k, 0), (k, Different(drawn[k], air)));
        }

        // The comparison sees that rounding.
        await using var rounded = HostRig.Start(show, new MediaFiles(), clock: new ManualClock());
        await rounded.Host.Stage!.WhenSettledAsync(rounded.Engine.Store.Current.Revision).WaitAsync(HostRig.Patience);
        Assert.NotEqual(0, Different(drawn[0], await rounded.ReadUntil("op_t", px => Clips.IndexIn(px, 64) == 0 && HostRig.At(px, 64, 32, 30).G > 64)));
    }

    /// <summary>The frames of a two-second clip an export draws otherwise than the air does, or why it draws none.</summary>
    private static async Task<List<string>> AgainstTheAir(string name, string args, int rate)
    {
        const int seconds = 2;
        using var files = new ExportShow();
        var show = Plays([ExportShow.Clip("Opening", files.Encoded(name, args), seconds)], PlaylistItem.For("it_a", SourceRef.Media("Opening"), "a"));
        var request = ExportShow.Request(show, null) with { Rate = new FrameRate(rate, 1) };
        var drawn = new List<byte[]>();
        try
        {
            await using var engine = await ExportEngine.StartAsync(request, CancellationToken.None);
            for (var k = 0; k < seconds * rate; k++)
                drawn.Add((await Frame(engine, k))[0]);
        }
        catch (ExportException ex)
        {
            return [$"{name}: {ex.Message}"];
        }

        var media = new Watched();
        var clock = new ManualClock();
        await using var node = HostRig.Start(ProjectJson.Deserialize(request.Project), media, clock: clock);
        await node.Ok("PLAYLIST GO pl_main");
        var different = new List<string>();
        for (var k = 0; k < drawn.Count; k++)
        {
            var at = request.Rate.TimeOf(k);
            await node.Engine.Lane.RunAsync(() =>
            {
                clock.NowNs = at;
                node.Engine.Playback.Tick(node.Engine.Store.Project, at);
            });
            var air = await Air(node, () => media.Has("Opening", at) && media.Has("Opening", at + 50_000_000), "op_t");
            if (Different(drawn[k], air[0]) > 0)
                different.Add($"{name}: frame {k}");
        }
        return different;
    }

    /// <summary>A clip played faster shows the frame of each instant too, those another frame is made from no more than the others.</summary>
    [Host.FfmpegFact]
    public async Task AClipPlayedFasterGivesEveryFrameItPasses()
    {
        foreach (var transition in new[] { TransitionKind.Cut, TransitionKind.Fade })
            foreach (var rate in new[] { 2, 3 })
                await Faster(rate, transition);
    }

    private static async Task Faster(int rate, TransitionKind transition)
    {
        using var files = new ExportShow();
        var path = files.Encoded("between.mp4", $"-i \"{Clips.Counted(8.4)}\" -an -c:v mpeg4 -q:v 2 -bf 2");
        var show = Plays([ExportShow.Clip("Opening", path, 8.4)], Colour("it_a", "#000000") with { DurationNs = 400_000_000 },
            PlaylistItem.For("it_b", SourceRef.Media("Opening"), "b") with { Rate = rate, Transition = transition, TransitionNs = 160_000_000 });
        await using var engine = await ExportEngine.StartAsync(ExportShow.Request(show, null), CancellationToken.None);
        await Frame(engine, 0);
        // The clip's first frame is at the switch, or where the fade into it opens.
        var from = transition == TransitionKind.Cut ? 10 : 6;
        for (var k = 1; k < from + 65; k++)
        {
            var picture = (await Frame(engine, k))[0];
            if (k >= 11)
                Assert.Equal((k, (k - from) * rate), (k, Clips.IndexIn(picture, 64)));
        }
    }

    [Host.FfmpegFact]
    public async Task FramesDrawnOutOfOrderAreThoseDrawnInOrder()
    {
        using var show = new ExportShow();
        await using var engine = await ExportEngine.StartAsync(ExportShow.Request(show.Everything(), show.Folder.FullName), CancellationToken.None);
        long[] some = [0, 1, 14, 15, 20, 24, 25, 49, 50, 52];
        var inOrder = new List<byte[][]>();
        foreach (var k in some)
            inOrder.Add(await Frame(engine, k));
        foreach (var n in new[] { 7, 2, 9, 4, 0, 5 })
        {
            var again = await Frame(engine, some[n]);
            for (var i = 0; i < Outputs.Length; i++)
                Assert.True(inOrder[n][i].AsSpan().SequenceEqual(again[i]), $"frame {some[n]} of {Outputs[i]} is another when it is drawn out of order");
        }
    }

    private const string Broken = """
        /*{ "ISFVSN": "2", "INPUTS": [ { "NAME": "inputImage", "TYPE": "image" } ] }*/
        void main() { gl_FragColor = IMG_THIS_PIXEL(inputImage) * nowhere; }
        """;

    /// <summary>One output of a flat grey, with a chain.</summary>
    private static Project Grey(params FxSlot[] slots) =>
        HostRig.WithOutputs(HostRig.Screen("op_t", SourceRef.Solid("#284664"), 64, 36) with { Fx = new([.. slots]) });

    /// <summary>A second of one colour and then of another, each with its own effect.</summary>
    [Fact]
    public async Task AnEffectIsCompiledBeforeTheFirstFrameOfItsCueWhicheverCueThatIs()
    {
        static PlaylistItem Item(string id, string colour, FxSlot slot) =>
            PlaylistItem.For(id, SourceRef.Solid(colour), id) with { DurationNs = 1_000_000_000, Fx = new([slot]) };
        var show = HostRig.WithOutputs(HostRig.Screen("op_t", SourceRef.Playlist("pl_main"), 64, 36)) with
        {
            Playlists =
            [
                new Playlist("pl_main", "Main",
                [
                    Item("it_a", "#284664", ExportShow.Slot("fx00000001", "fx.invert")),
                    Item("it_b", "#FF0000", ExportShow.Slot("fx00000002", "fx.hsl") with { Params = ParamSet.Empty.With("saturation", 0.0) }),
                ], false, null),
            ],
        };
        await using var engine = await ExportEngine.StartAsync(ExportShow.Request(show, null), CancellationToken.None);
        Assert.Equal((215, 185, 155), HostRig.At((await Frame(engine, 0))[0], 64, 10, 10));
        var (r, g, b) = HostRig.At((await Frame(engine, 25))[0], 64, 10, 10);
        Assert.Equal((r, r), (g, b));
    }

    /// <summary>What is wrong with an output nobody asked for, or with a mesh no surface is on, stops no file.</summary>
    [Host.FfmpegFact]
    public async Task AFaultOutsideWhatIsAskedForStopsNothing()
    {
        using var files = new ExportShow();
        var broken = ExportShow.Isf("fa000000b1", Broken);
        MeasuredCorrection gone = new(new MeasuredWarp(9, 7, "align/gone/warp.pfm", "00", 0.1), null, null, null, 0.1, "", "", "gone", 1);
        static MeshAsset Lost() => new("ms_old", "Old set", MeshOrigin.Imported, "old.obj", "", "", ParamSet.Empty, 0, 0);
        var other = HostRig.Screen("op_other", SourceRef.Solid("#FFFFFF"), 64, 36);
        var show = Grey() with
        {
            Media = [ExportShow.Clip("Opening", "/nowhere/gone.mp4", 3)],
            FxAssets = [broken],
            Generators = [new("gn_lost", "Lost", "pattern.nosuch", ParamSet.Empty)],
            Stage = Stage.Empty with { Meshes = [Lost()] },
        };
        Output[] others =
        [
            other with { Source = SourceRef.Media("Opening") }, other with { Source = SourceRef.Generator("gn_lost") },
            other with { Fx = new([ExportShow.Slot("fx00000009", FxCatalog.AssetKindId(broken.Id))]) }, other with { Measured = gone },
        ];
        foreach (var o in others)
        {
            var request = ExportShow.Request(show with { Outputs = [show.Outputs[0], o] }, files.Folder.FullName, "op_t");
            await using var engine = await ExportEngine.StartAsync(request, CancellationToken.None);
            Assert.Equal((40, 70, 100), HostRig.At((await Frame(engine, 0))[0], 64, 10, 10));
        }

        // One output of a blend is asked for: the other's fault is its own, and a surface's mesh is its picture.
        var wall = files.Everything();
        var neighbour = wall with { Outputs = [.. wall.Outputs.Select(o => o.Id == "op_right" ? o with { Measured = gone } : o)] };
        Assert.StartsWith("op_right: ", await Fails(ExportShow.Request(neighbour, files.Folder.FullName, "op_left")), StringComparison.Ordinal);
        var off = wall with { Stage = wall.Stage with { Meshes = [Lost() with { Id = "ms_wall" }] } };
        Assert.StartsWith("Old set: ", await Fails(ExportShow.Request(off, files.Folder.FullName, "op_left")), StringComparison.Ordinal);
    }

    /// <summary>A surface with a chain has one picture, at the size of the largest projector: also when that one is not asked for.</summary>
    [Fact]
    public async Task AProjectorAskedForAloneShowsWhatItShowsBesideALargerOne()
    {
        static Output On(string id, int w, int h) => HostRig.Screen(id, SourceRef.None, w, h) with { Mode = OutputMode.Projector, ProjectorId = "pj_a", Blend = BlendSettings.Default with { Auto3D = false } };
        var show = HostRig.WithOutputs(On("op_small", 96, 54), On("op_large", 384, 216)) with
        {
            Generators = [new("gn_grid", "Grid", "pattern.testcard", ParamSet.Empty)],
            Stage = Stage.Empty with
            {
                Meshes = [new MeshAsset("ms_wall", "Wall", MeshOrigin.Primitive, "", "", "plane", ParamSet.Empty.With("width", 6.0).With("height", 3.0), 0, 0)],
                Surfaces = [new Surface("sf_wall", "Wall", "ms_wall", Transform3.Identity, [], SurfaceContent.Empty with { Source = SourceRef.Generator("gn_grid") }, 1, [], true, false, "#ffffff", [])
                {
                    Fx = new([ExportShow.Slot("fx00000001", "fx.invert")]),
                }],
                Projectors = [new("pj_a", "A", Intrinsics.FromThrowRatio(96, 54, 1.0), LensDistortion.None, Pose.LookAt(new Vec3d(0, 0, 4), Vec3d.Zero, Vec3d.UnitY), 0, "#ffffff", false, [], SolveLocks.None, 0)],
            },
        };
        await using var both = await ExportEngine.StartAsync(ExportShow.Request(show, null), CancellationToken.None);
        await using var alone = await ExportEngine.StartAsync(ExportShow.Request(show, null, "op_small"), CancellationToken.None);
        Assert.Equal(0, Different((await Frame(both, 0))[0], (await Frame(alone, 0))[0]));
    }

    [Fact]
    public async Task AnEffectThatDoesNotCompileStopsTheExportByName()
    {
        var asset = ExportShow.Isf("fa000000b1", Broken);
        var slot = ExportShow.Slot("fx00000001", FxCatalog.AssetKindId(asset.Id)) with { Name = "Glow" };
        var why = await Fails(ExportShow.Request(Grey(slot) with { FxAssets = [asset] }, null));
        Assert.StartsWith("the effect Glow could not be drawn at 0.000 s: ", why, StringComparison.Ordinal);
        Assert.Contains("nowhere", why, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AGeneratorThatShowsItsErrorCardStopsTheExportByName()
    {
        var show = HostRig.WithOutputs(HostRig.Screen("op_t", SourceRef.Generator("gn_lost"), 64, 36)) with
        {
            Generators = [new("gn_lost", "Lost", "pattern.nosuch", ParamSet.Empty)],
        };
        Assert.StartsWith("Lost could not be drawn at 0.000 s: ", await Fails(ExportShow.Request(show, null)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TwoRunsWithFeedbackAreEqualToTheByteAndItFeedsBackFromTheFirstFrame()
    {
        var show = HostRig.WithOutputs(HostRig.Screen("op_t", SourceRef.Generator("gn_motion"), 64, 36) with
        {
            Fx = new([ExportShow.Slot("fx00000001", "fx.feedback")]),
        }) with { Generators = [new("gn_motion", "Motion", "pattern.motion", ParamSet.Empty)] };
        var runs = new List<List<byte[]>>();
        for (var run = 0; run < 2; run++)
        {
            await using var engine = await ExportEngine.StartAsync(ExportShow.Request(show, null), CancellationToken.None);
            var frames = new List<byte[]>();
            for (var k = 0; k < 20; k++)
                frames.Add((await Frame(engine, k))[0]);
            runs.Add(frames);
        }
        Assert.Equal(runs[0], runs[1]);

        // What the warm-up drew is not in the first frame: it is the picture with nothing before it.
        await using var plain = await ExportEngine.StartAsync(ExportShow.Request(show with { Outputs = [show.Outputs[0] with { Fx = FxChain.Empty }] }, null), CancellationToken.None);
        Assert.Equal((await Frame(plain, 0))[0], runs[0][0]);
        Assert.NotEqual((await Frame(plain, 19))[0], runs[0][19]);
    }

    /// <summary>A field first met in a later cue has its past to run in, over several draws: its first frame is still the whole field, and
    /// an effect that feeds back, which each of those draws would move, is refused with it.</summary>
    [Fact]
    public async Task AFieldMetInALaterCueIsWholeInItsFirstFrame()
    {
        static Project Show(params PlaylistItem[] items) => HostRig.WithOutputs(HostRig.Screen("op_t", SourceRef.Playlist("pl_main"), 64, 36)) with
        {
            Generators = [new("gn_sparks", "Sparks", "particles.flow", ParamSet.Empty.With("count", 65536))],
            Playlists = [new Playlist("pl_main", "Main", [.. items], false, null)],
        };
        var grey = PlaylistItem.For("it_a", SourceRef.Solid("#284664"), "a") with { DurationNs = 1_000_000_000 };
        var sparks = PlaylistItem.For("it_b", SourceRef.Generator("gn_sparks"), "b") with { DurationNs = 4_000_000_000 };
        var later = Show(grey, sparks);

        await using var onFromTheStart = await ExportEngine.StartAsync(ExportShow.Request(Show(sparks), null), CancellationToken.None);
        await using var engine = await ExportEngine.StartAsync(ExportShow.Request(later, null), CancellationToken.None);
        await Frame(engine, 0);
        // A cue's field counts from its cue: at the cut it is the one a show that opens with it has at 0, but for the frame's own dither.
        var whole = (await Frame(onFromTheStart, 0))[0];
        Assert.True(whole.Where((_, i) => i % 4 != 3).Any(v => v > 40), "the field is dark");
        Assert.InRange(Most(whole, (await Frame(engine, 25))[0]), 0, 1);
        Assert.True(Most(whole, (await Frame(onFromTheStart, 25))[0]) > 40, "the field stands still");

        var fed = later with { Outputs = [later.Outputs[0] with { Fx = new([ExportShow.Slot("fx00000001", "fx.feedback")]) }] };
        await using var refused = await ExportEngine.StartAsync(ExportShow.Request(fed, null), CancellationToken.None);
        var why = await Assert.ThrowsAsync<ExportException>(() => refused.FrameAsync(25, CancellationToken.None));
        Assert.StartsWith("Sparks was still settling at 1.000 s, and an effect that feeds back", why.Message, StringComparison.Ordinal);
    }

    /// <summary>A HAP clip goes to the GPU in its own blocks, and gives the frame of each instant as a decoded one does.</summary>
    [Host.FfmpegFact]
    public async Task AHapClipGivesTheFrameOfEachInstant()
    {
        using var files = new ExportShow();
        var clip = ExportShow.Clip("Opening", files.Hap("opening.mov", 2), 2);
        var show = HostRig.WithOutputs(HostRig.Screen("op_t", SourceRef.Playlist("pl_main"), 64, 48)) with
        {
            Media = [clip with { Info = clip.Info with { VideoCodec = "hap" } }],
            Playlists = [new Playlist("pl_main", "Main", [PlaylistItem.For("it_a", SourceRef.Media("Opening"), "a")], false, null)],
        };
        await using var engine = await ExportEngine.StartAsync(ExportShow.Request(show, null), CancellationToken.None);
        foreach (var k in new[] { 0, 1, 2, 30, 49, 7 })
            Assert.Equal(k, Clips.IndexIn((await Frame(engine, k))[0], 64));
    }

    [Host.FfmpegFact]
    public async Task AFileThatIsNotThereStopsTheExportByNameAndInstant()
    {
        var show = HostRig.WithOutputs(HostRig.Screen("op_t", SourceRef.Playlist("pl_main"), 64, 48)) with
        {
            Media = [ExportShow.Clip("Opening", "/nowhere/gone.mp4", 3)],
            Playlists = [new Playlist("pl_main", "Main", [PlaylistItem.For("it_a", SourceRef.Media("Opening"), "a")], false, null)],
        };
        var why = await Fails(ExportShow.Request(show, null));
        Assert.StartsWith("Opening had no frame at 0.000 s (", why, StringComparison.Ordinal);
        // The words go to a job's list and its sheet: the file by its name, no folder of this machine.
        Assert.Contains("gone.mp4", why, StringComparison.Ordinal);
        Assert.DoesNotContain("nowhere", why, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("cannot open C:/shows/day/gone.mp4: no", "C:/shows/day/gone.mp4")]
    [InlineData(@"cannot open C:\shows\day\gone.mp4: no", "C:/shows/day/gone.mp4")]
    [InlineData("cannot open C:/shows/day/gone.mp4: no", @"C:\shows\day\gone.mp4")]
    [InlineData(@"cannot open C:\shows/day/gone.mp4: no", @"C:\shows/day/gone.mp4")]
    [InlineData("cannot open /nowhere/gone.mp4: no", "/nowhere/gone.mp4", "/nowhere/day/other.mp4")]
    [InlineData("cannot open /nowhere/day/gone.mp4: no", "/nowhere/first.mp4", "/nowhere/day/other.mp4")]
    [InlineData("cannot open /nowhere/gone.mp4: no", "/nowhere/gone.mp4/")]
    public void AFolderIsTakenOutOfTheWordsWithEitherSeparator(string words, params string[] files) =>
        Assert.Equal("cannot open gone.mp4: no", ExportEngine.NoFolder(words, files));

    [Theory]
    [InlineData("read and/or write", "/a.mp4")]
    [InlineData("read and/or write", "a.mp4")]
    [InlineData("read and/or write", "")]
    public void AFileAtARootOrWithNoFolderLeavesTheWordsAlone(string words, string file) =>
        Assert.Equal(words, ExportEngine.NoFolder(words, [file]));

    [Fact]
    public async Task OneStepIsOneDrawAndAHostThatEndsAnswersTheStepsItOwes()
    {
        var host = RenderHost.TryCreate(RenderHostOptions.Default with { Windows = false, Steps = true }, out var why) ?? throw new InvalidOperationException(why);
        await using var engine = new EngineCore(EngineServices.ForTests(new ManualClock()) with { Outputs = host }, Grey());
        host.Start(engine);
        var first = await host.StepAsync(r => r.Frame).WaitAsync(HostRig.Patience);
        await Task.Delay(200);
        Assert.Equal(first + 1, await host.StepAsync(r => r.Frame).WaitAsync(HostRig.Patience));
        await host.DisposeAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => host.StepAsync(r => r.Frame).WaitAsync(HostRig.Patience));
    }

    [Fact]
    public async Task ANodesOptionsLeaveBothSeamsOff()
    {
        Assert.False(RenderHostOptions.Default.Steps);
        await using var node = HostRig.Start(Grey());
        await node.Host.FramesAsync(2).WaitAsync(HostRig.Patience);
        Assert.False(node.Engine.Fx.Pass!.HoldsAll);
        await Assert.ThrowsAsync<InvalidOperationException>(() => node.Host.StepAsync(r => r.Frame));
    }
}
