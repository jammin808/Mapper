using System.Collections.Immutable;
using System.Diagnostics;
using PlayMap.Core.Media;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Show;
using PlayMap.Core.Wire;
using PlayMap.Engine.Rendering;
using PlayMap.Engine.Tests.Rendering;
using PlayMap.Render.Projection;

namespace PlayMap.Engine.Tests.Stills;

/// <summary>Pictures of the stage made by the render host between frames: each its own view, after the clips have opened and the models
/// have loaded, never into an armed show; every wait has its end, and neither the outputs nor an idle node pay for them.</summary>
[Collection("render host")]
public sealed class StillsHostTests
{
    private const int W = 160;
    private const int H = 90;

    /// <summary>Limits a slow machine drawing in software keeps: what is asserted is never how fast it was.</summary>
    private static readonly StillLimits Slow = new() { Wait = HostRig.Patience, SettleFor = HostRig.Patience, SettleEvery = TimeSpan.FromMilliseconds(5) };

    private static readonly MeshAsset Square = new("ms_square", "Square", MeshOrigin.Primitive, "", "", "plane", ParamSet.Empty, 0, 0);

    /// <summary>A two-metre square facing the audience at x.</summary>
    private static Surface Wall(string id, double x, SourceRef? content, string mesh = "ms_square") =>
        new(id, id, mesh, new Transform3(new Vec3d(x, 0, 0), Vec3d.Zero, new Vec3d(2, 2, 2)), [], content is null ? SurfaceContent.Empty : SurfaceContent.Empty with { Source = content },
            1, [], true, false, "#C04020", []);

    private static Project Of(params Surface[] surfaces) =>
        Project.CreateDefault("Stills") with { Stage = Stage.Empty with { Meshes = [Square], Surfaces = [.. surfaces] } };

    /// <summary>An eye 4 m in front of x: a wall there covers the middle of the picture, and one 10 m aside is out of it.</summary>
    private static StillShot At(string name, double x, bool smooth = true) =>
        new(name, new EditorCamera(Intrinsics.FromFieldOfView(W, H, 60), Pose.LookAt(new Vec3d(x, 0, 4), new Vec3d(x, 0, 0), Vec3d.UnitY),
            ShowContent: true, ShowFrusta: false, ShowFloor: false) { EmptyInColour = true }, smooth);

    private static Task<StillSet> Make(HostRig rig, StillLimits limits, CancellationToken ct, params StillShot[] shots) =>
        ((IStageStills)rig.Host).MakeStillsAsync(rig.Engine.Store.Current.Revision, [.. shots], W, H, limits, ct);

    private static Task<StillSet> Make(HostRig rig, StillLimits limits, params StillShot[] shots) =>
        Make(rig, limits, CancellationToken.None, shots).WaitAsync(HostRig.Patience * 3);

    private static (int R, int G, int B) Middle(StillPicture picture) => HostRig.At(picture.Bgra, W, W / 2, H / 2);

    private static MediaItem Clip(string path) => new("md_clip", "Side", MediaKind.Video, path, "", 0,
        MediaInfo.Unknown with { DurationNs = 2_000_000_000, Width = 64, Height = 48, FrameRate = "25" }, []);

    /// <summary>A library whose clips open only once they are let.</summary>
    private sealed class LateMedia : IMediaBackend, IDisposable
    {
        private readonly ManualResetEventSlim _let = new();
        private int _asked;

        /// <summary>Clips a draw has asked for.</summary>
        public int Asked => Volatile.Read(ref _asked);

        public void Let() => _let.Set();

        public Task<MediaImport> ImportAsync(string location, IProgress<double>? progress, CancellationToken ct) =>
            throw new NotSupportedException("tests import nothing");

        public IVideoSource? Open(MediaItem item)
        {
            Interlocked.Increment(ref _asked);
            return _let.Wait(HostRig.Patience * 3) ? PlayMap.Media.MediaSources.Open(item) : null;
        }

        public MediaReadiness Readiness(MediaItem item) => new(true, true, true, true, "ready");

        public string? PathForHash(string contentHash) => null;

        public void Dispose() => _let.Dispose();
    }

    /// <summary>A set's rule for its members that throws every time after the first, when the set was filled.</summary>
    private sealed class Breaks(Exception? with = null) : IEqualityComparer<string>
    {
        private int _asked;

        public bool Equals(string? x, string? y) => string.Equals(x, y, StringComparison.Ordinal);

        public int GetHashCode(string obj) => Interlocked.Increment(ref _asked) > 1 ? throw with ?? new InvalidOperationException("the draw broke") : 0;
    }

    [Fact]
    public async Task EachPictureOfASetIsTheViewItWasAskedFor()
    {
        await using var rig = HostRig.Start(Of(Wall("sf_r", -10, SourceRef.Solid("#FF0000")), Wall("sf_g", 0, SourceRef.Solid("#00FF00")), Wall("sf_e", 10, null)));

        var set = await Make(rig, Slow, At("left", -10), At("middle", 0, smooth: false), At("right", 10));

        Assert.Null(set.Failed);
        Assert.Empty(set.Missing);
        Assert.Equal(["left", "middle", "right"], set.Pictures.Select(p => p.Name));
        Assert.All(set.Pictures, p => Assert.Equal((W, H, W * H * 4), (p.Width, p.Height, p.Bgra.Length)));
        var (left, middle, right) = (Middle(set.Pictures[0]), Middle(set.Pictures[1]), Middle(set.Pictures[2]));
        Assert.True(left is { R: > 200, G: < 20, B: < 20 }, $"left {left}");
        Assert.True(middle is { R: < 20, G: > 200, B: < 20 }, $"middle {middle}");
        // The wall without content stands in its own colour, #C04020, shaded.
        Assert.True(right.R > 60 && right.R > 2 * right.G && right.G > right.B, $"right {right}");
    }

    [Fact]
    public async Task AClipThatOpensLateIsInThePicture()
    {
        using var media = new LateMedia();
        await using var rig = HostRig.Start(Of(Wall("sf_1", 0, SourceRef.Media("md_clip"))) with { Media = [Clip(Clips.Solid("0x00FF00", 2))] }, media);

        var making = Make(rig, Slow, At("front", 0));
        Assert.True(await Host.Eventually.TrueAsync(() => media.Asked > 0, (int)HostRig.Patience.TotalMilliseconds), "no draw asked for the clip");
        await rig.Host.FramesAsync(20).WaitAsync(HostRig.Patience);
        media.Let();
        var set = await making;

        Assert.Null(set.Failed);
        Assert.Empty(set.Missing);
        var middle = Middle(Assert.Single(set.Pictures));
        Assert.True(middle is { R: < 30, G: > 200, B: < 30 }, $"{middle}");
    }

    [Fact]
    public async Task AClipThatNeverOpensIsNamedAndWaitedForNoLongerThanItsLimit()
    {
        using var media = new LateMedia();
        await using var rig = HostRig.Start(Of(Wall("sf_1", 0, SourceRef.Media("md_clip")), Wall("sf_2", 10, SourceRef.Media("md_clip"))) with { Media = [Clip("/clips/none.mp4")] }, media);

        var began = Stopwatch.StartNew();
        var set = await Make(rig, Slow with { SettleFor = TimeSpan.FromMilliseconds(400) }, At("front", 0), At("side", 10));
        media.Let();

        Assert.Null(set.Failed);
        Assert.Equal(2, set.Pictures.Length);
        Assert.Equal(SourceRef.Media("md_clip"), Assert.Single(set.Missing));
        Assert.True(began.Elapsed >= TimeSpan.FromMilliseconds(400), $"{began.Elapsed}: the clip was given no time");
        Assert.True(began.Elapsed < HostRig.Patience, $"{began.Elapsed}: the wait did not end at its limit");
    }

    [Fact]
    public async Task AShowThatArmsAfterTheFirstDrawStopsTheSet()
    {
        using var media = new LateMedia();
        await using var rig = HostRig.Start(Of(Wall("sf_1", 0, SourceRef.Media("md_clip"))) with { Media = [Clip("/clips/none.mp4")] }, media);

        var making = Make(rig, Slow with { SettleFor = TimeSpan.FromSeconds(4) }, At("front", 0));
        Assert.True(await Host.Eventually.TrueAsync(() => media.Asked > 0, (int)HostRig.Patience.TotalMilliseconds), "no draw asked for the clip");
        await rig.Ok("SHOW ARM");
        var set = await making;
        media.Let();

        Assert.Equal("stopped: the show armed", set.Failed);
        Assert.Empty(set.Pictures);
        Assert.Empty(set.Missing);
    }

    [Fact]
    public async Task ASetNeverMakesTwoCardsInOneFrame()
    {
        const int Cards = 8;
        var project = Of([.. Enumerable.Range(0, Cards).Select(i => Wall($"sf_{i}", i * 3, SourceRef.Generator("gn_card")))]);
        await using var rig = HostRig.Start(project with { Generators = [new Generator("gn_card", "Test card", "pattern.testcard", ParamSet.Empty)] });
        StillShot Still(string name, double x) =>
            At(name, x) with { Camera = At(name, x).Camera with { Look = new StillLook(new Vec3d(-2, -1, -1), new Vec3d(24, 2, 1), new Vec3d(0, 0, 1)) } };
        var making = Make(rig, Slow, Still("front", 0), Still("side", 6));
        var seen = new List<(long Frame, int Cards)>();
        while (!making.IsCompleted)
        {
            seen.Add(await rig.Host.InvokeAsync(r => (r.Frame, r.Generators)).WaitAsync(HostRig.Patience));
            await rig.Host.FramesAsync(1).WaitAsync(HostRig.Patience);
        }
        Assert.Null((await making).Failed);
        Assert.Equal(Cards, seen.Max(s => s.Cards));
        foreach (var (a, b) in seen.Zip(seen.Skip(1)))
            Assert.True(b.Cards - a.Cards <= b.Frame - a.Frame + 1, $"{b.Cards - a.Cards} cards in {b.Frame - a.Frame} frames");
    }

    [Fact]
    public async Task AModelStillLoadingIsWaitedFor()
    {
        // A million squares each, made one after another: many frames pass before the last, which is the one shown.
        MeshAsset Large(int i) => new($"ms_{i}", $"Large {i}", MeshOrigin.Primitive, "", "", "plane", ParamSet.Empty.With("segments", 1000), 0, 0);
        var project = Of(Wall("sf_1", 0, SourceRef.Solid("#0000FF"), "ms_3"));
        await using var rig = HostRig.Start(project with { Stage = project.Stage with { Meshes = [Large(0), Large(1), Large(2), Large(3)] } });

        var set = await Make(rig, Slow, At("front", 0, smooth: false));

        Assert.Null(set.Failed);
        var middle = Middle(Assert.Single(set.Pictures));
        Assert.True(middle is { R: < 20, G: < 20, B: > 200 }, $"{middle}");
    }

    [Fact]
    public async Task AModelThatWouldHoldAFrameIsLeftOutWhileAPictureLeavesThisNode()
    {
        var large = new MeshAsset("ms_large", "Large", MeshOrigin.Primitive, "", "", "plane", ParamSet.Empty.With("segments", 1000), 0, 0);
        var project = Of(Wall("sf_back", 0, SourceRef.Solid("#FF0000")), Wall("sf_front", 0, SourceRef.Solid("#0000FF"), "ms_large"));
        project = project with
        {
            Stage = project.Stage with
            {
                Meshes = [Square, large],
                Surfaces = [project.Stage.Surfaces[0], project.Stage.Surfaces[1] with { Transform = new Transform3(new Vec3d(0, 0, 0.5), Vec3d.Zero, new Vec3d(2, 2, 2)) }],
            },
            Outputs = [HostRig.Screen("op_1", SourceRef.Solid("#FFFFFF"), 64, 36, OutputKind.Ndi)],
        };
        await using var rig = HostRig.Start(project);
        Task<int> Uploads() => rig.Host.InvokeAsync(r => r.MeshUploads).WaitAsync(HostRig.Patience);

        var set = await Make(rig, Slow, At("front", 0));

        Assert.Null(set.Failed);
        Assert.Equal(["sf_front"], set.LeftOut);
        var middle = Middle(Assert.Single(set.Pictures));
        Assert.True(middle is { R: > 200, G: < 20, B: < 20 }, $"{middle}");
        Assert.Equal(1, await Uploads());

        // Nothing leaves the node: there is no frame to hold.
        await rig.Ok("OUTPUT ENABLE op_1 OFF");
        set = await Make(rig, Slow, At("front", 0));
        Assert.Null(set.Failed);
        Assert.Empty(set.LeftOut);
        middle = Middle(Assert.Single(set.Pictures));
        Assert.True(middle is { R: < 20, G: < 20, B: > 200 }, $"{middle}");
        Assert.Equal(2, await Uploads());
    }

    [Fact]
    public async Task ADrawThatThrowsFailsItsSetAloneAndTheNextOneIsMade()
    {
        await using var rig = HostRig.Start(Of(Wall("sf_1", 0, SourceRef.Solid("#FF0000"))));
        var before = rig.Host.Stats.Frames;
        var good = At("front", 0);
        // The selection is asked in the middle of the pass that draws the surfaces.
        var broken = good with { Name = "broken", Camera = good.Camera with { Selected = new HashSet<string>(["sf_1"], new Breaks()) } };

        var failed = await Make(rig, Slow, good, broken);
        var next = await Make(rig, Slow, good);

        Assert.Equal("broken: the draw failed (InvalidOperationException: the draw broke)", failed.Failed);
        Assert.Empty(failed.Pictures);
        Assert.Null(next.Failed);
        Assert.True(Middle(Assert.Single(next.Pictures)) is { R: > 200, G: < 20, B: < 20 });
        Assert.DoesNotContain(rig.Engine.Journal.Recent(100), row => row.Kind == "fault");
        Assert.True(rig.Host.Stats.Frames > before);
    }

    [Fact]
    public async Task NoWordsOfAFailedSetSayWhereThisMachineKeepsItsFiles()
    {
        await using var rig = HostRig.Start(Of(Wall("sf_1", 0, SourceRef.Solid("#FF0000"))));
        var good = At("front", 0);
        // The system's words for a file name it whole, the user's name in it.
        foreach (var why in new Exception[]
        {
            new IOException("Read-only file system : '/run/user/ann/playmap/x.preview'"),
            new UnauthorizedAccessException(@"Access to the path 'C:\Users\Ann Lee\AppData\Local\PlayMap\run' is denied."),
            new DllNotFoundException(@"Unable to load '\\server\ann\d3dcompiler_47.dll'"),
        })
        {
            var drawn = await Make(rig, Slow, good with { Camera = good.Camera with { Selected = new HashSet<string>(["sf_1"], new Breaks(why)) } });
            Assert.Equal($"front: the draw failed ({why.GetType().Name})", drawn.Failed);

            rig.Host.StillRoomForTests = _ => throw why;
            var ring = await Make(rig, Slow, good);
            rig.Host.StillRoomForTests = null;
            Assert.Equal(why is DllNotFoundException ? "the set failed (DllNotFoundException)"
                : "the pictures' ring could not be made: its disk is full, or its folder cannot be written", ring.Failed);
        }
        Assert.Null((await Make(rig, Slow, good)).Failed);
    }

    [Fact]
    public async Task ADiskWithNoRoomForTheRingEndsTheSetInWordsBeforeAnyDraw()
    {
        await using var rig = HostRig.Start(Of(Wall("sf_1", 0, SourceRef.Solid("#FF0000"))));
        var bytes = PreviewRing.FileBytes(W, H);
        rig.Host.StillRoomForTests = _ => 2 * bytes - 1;
        var set = await Make(rig, Slow, At("front", 0));
        Assert.Equal("the pictures' ring could not be made: the disk of the runtime folder has no room for it", set.Failed);
        Assert.Empty(Directory.GetFiles(PreviewRing.DefaultFolder(), $"playmap-{rig.Engine.Services.Settings.NodeId}-~still~*"));
        rig.Host.StillRoomForTests = _ => 2 * bytes;
        Assert.Null((await Make(rig, Slow, At("front", 0))).Failed);
    }

    [LinuxFact]
    public void ARingsRoomIsTakenOnTheDiskAsItIsMadeAndADiskThatCannotGiveItSaysSo()
    {
        const long bytes = 3_000_000;
        var path = Path.Combine(Path.GetTempPath(), "playmap-reserve-" + Guid.NewGuid().ToString("N"));
        try
        {
            using (var made = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.ReadWrite))
            {
                made.Write([1, 2, 3]);
                made.SetLength(bytes);
                RenderHost.Reserve(path, bytes);
                Assert.Equal(bytes, made.Length);
            }
            var file = File.ReadAllBytes(path);
            Assert.Equal([1, 2, 3, 0], file[..4]);
            Assert.True(file.AsSpan(4).IndexOfAnyExcept((byte)0) < 0);
            using var du = Process.Start(new ProcessStartInfo("du", ["-k", path]) { RedirectStandardOutput = true })!;
            var kilobytes = int.Parse(du.StandardOutput.ReadToEnd().Split('\t')[0], System.Globalization.CultureInfo.InvariantCulture);
            Assert.True(kilobytes * 1024L >= bytes - PreviewRing.HeaderBytes, $"{kilobytes} KB of {bytes} bytes are on the disk");
        }
        finally
        {
            File.Delete(path);
        }
        Assert.Throws<IOException>(() => RenderHost.Reserve("/dev/full", bytes));
    }

    [Fact]
    public async Task ARendererThatDoesNotAnswerEndsTheSetAtItsLimit()
    {
        await using var rig = HostRig.Start(Of(Wall("sf_1", 0, SourceRef.Solid("#FF0000"))));
        await ((IStageStills)rig.Host).StageInUseAsync(rig.Engine.Store.Current.Revision, false, Slow, CancellationToken.None).WaitAsync(HostRig.Patience);
        using var held = new ManualResetEventSlim();
        using var reached = new ManualResetEventSlim();
        var holding = rig.Host.InvokeAsync(_ =>
        {
            reached.Set();
            return held.Wait(HostRig.Patience);
        });
        try
        {
            Assert.True(reached.Wait(HostRig.Patience));

            var set = await Make(rig, Slow with { Wait = TimeSpan.FromMilliseconds(300) }, At("front", 0));
            Assert.Equal("the renderer drew no frame within 0.3 s", set.Failed);

            // A person's cancel ends it as a cancel, with the renderer still held.
            using var cancel = new CancellationTokenSource();
            var making = Make(rig, Slow, cancel.Token, At("front", 0));
            await cancel.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => making.WaitAsync(HostRig.Patience));
        }
        finally
        {
            held.Set();
        }
        Assert.True(await holding.WaitAsync(HostRig.Patience));
        Assert.Null((await Make(rig, Slow, At("front", 0))).Failed);
    }

    [Fact]
    public async Task AHostThatStopsEndsTheSetItIsMakingAndAnyAskedForAfter()
    {
        using var media = new LateMedia();
        var rig = HostRig.Start(Of(Wall("sf_1", 0, SourceRef.Media("md_clip"))) with { Media = [Clip("/clips/none.mp4")] }, media);
        try
        {
            var making = Make(rig, Slow, At("front", 0));
            Assert.True(await Host.Eventually.TrueAsync(() => media.Asked > 0, (int)HostRig.Patience.TotalMilliseconds), "no draw asked for the clip");
            media.Let();
            await rig.Host.DisposeAsync();

            Assert.Equal("the renderer has stopped", (await making).Failed);
            Assert.Equal("the renderer has stopped", (await Make(rig, Slow, At("front", 0))).Failed);
            // The ring of a set the stop cut off goes with the renderer.
            await rig.Host.StillsLeft.WaitAsync(HostRig.Patience);
        }
        finally
        {
            await rig.Engine.DisposeAsync();
            rig.Beat.Dispose();
        }
    }

    [Fact]
    public async Task TheOutputsPicturesAreTheSameWhileASetIsMade()
    {
        var project = Of(Wall("sf_1", 0, SourceRef.Generator("gn_testcard")), Wall("sf_2", 10, null));
        project = project with { Outputs = [HostRig.Screen("op_1", SourceRef.Generator("gn_testcard"), 64, 36)] };
        await using var rig = HostRig.Start(project);
        await rig.Host.FramesAsync(5).WaitAsync(HostRig.Patience);
        var before = await rig.Read("op_1");
        Assert.True(before.Distinct().Count() > 2, "the output shows a picture");

        var making = Make(rig, Slow, At("front", 0), At("side", 10), At("front again", 0));
        var during = 0;
        do
        {
            Assert.Equal(before, await rig.Read("op_1"));
            during++;
        }
        while (!making.IsCompleted);

        Assert.Null((await making).Failed);
        Assert.True(during > 1, "the set was made between two readings");
        Assert.Equal(before, await rig.Read("op_1"));
    }

    /// <summary>Moves the show's clock on in steps the node's lane and a frame see each of.</summary>
    private static async Task Pass(HostRig rig, double ms)
    {
        for (var left = ms; left > 0; left -= 100)
        {
            rig.Clock.AdvanceMs(Math.Min(left, 100));
            var now = rig.Engine.LeaderNowNs;
            Assert.True(await OpsRig.Eventually(() => rig.Engine.ShowTickedNs >= now), "the lane did not tick");
            await rig.Host.FramesAsync(2).WaitAsync(HostRig.Patience);
        }
    }

    /// <summary>What holds the air holds it as before: the dark a waiting line laid, and a freeze's own picture. A set is no line that makes
    /// the room safe, and what it shows is the show's content under them.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASetLaysNoHoldOverTheAirAndLiftsNone(bool waiting)
    {
        Assert.True(WireGrammar.TryParse("STAGE STILL ALL", out var still, out _));
        Assert.True(WireGrammar.TryParse("BLACKOUT ON", out var black, out _));
        Assert.False(MakeSafe.Holds(still));
        var project = Of(Wall("sf_1", 0, SourceRef.Solid("#0000FF"))) with { Outputs = [HostRig.Screen("op_1", SourceRef.Solid("#FF0000"), W, H)] };
        await using var rig = HostRig.Start(project);
        async Task<(int R, int G, int B)> Air() => HostRig.At(await rig.Read("op_1"), W, W / 2, H / 2);
        var red = (255, 0, 0);
        Assert.Equal(red, await Air());

        using var line = new HeldLine(black, new SessionInfo("w1", "wire", "10.0.0.9", false, "Remote desk", true));
        if (waiting)
        {
            rig.Engine.Hear(line);
            await Pass(rig, MakeSafe.TurnWaitMs + 2);
            await Pass(rig, 10);
        }
        else
        {
            await rig.Ok("FREEZE ON");
            await rig.Ok("OUTPUT SOURCE op_1 color:#00FF00");
        }
        var held = waiting ? (0, 0, 0) : red;
        Assert.Equal(held, await Air());

        var making = Make(rig, Slow, At("front", 0), At("side", 10), At("front again", 0));
        do
            Assert.Equal(held, await Air());
        while (!making.IsCompleted);
        var set = await making;
        Assert.Null(set.Failed);
        Assert.Equal((0, 0, 255), Middle(set.Pictures[0]));
        Assert.Equal(held, await Air());

        if (waiting)
            line.Dispose();
        else
            await rig.Ok("FREEZE OFF");
        await Pass(rig, 2000);
        Assert.Equal(waiting ? red : (0, 255, 0), await Air());
    }

    [Fact]
    public async Task ASetLeavesNothingBehindAndAnIdleRendererAllocatesNothing()
    {
        await using var rig = HostRig.Start(Of(Wall("sf_1", 0, SourceRef.Solid("#FF0000"))));
        Assert.Null((await Make(rig, Slow, At("front", 0))).Failed);
        string[] Rings() => Directory.GetFiles(PreviewRing.DefaultFolder(), $"playmap-{rig.Engine.Services.Settings.NodeId}-~still~*");
        // A read under way when the set ended still has its ring.
        Assert.Single(Rings());
        await rig.Host.StillsLeft.WaitAsync(HostRig.Patience);
        Assert.Empty(Rings());

        await rig.Host.FramesAsync(40).WaitAsync(HostRig.Patience);
        Allocations.Begin();
        var before = rig.Host.Stats;
        await rig.Host.FramesAsync(90).WaitAsync(HostRig.Patience);
        var after = rig.Host.Stats;

        Assert.True(after.Frames - before.Frames >= 90);
        Assert.Equal(before.FramePathAllocatedBytes, after.FramePathAllocatedBytes);
        Assert.Equal(0, rig.Host.ViewsShown);
    }
}
