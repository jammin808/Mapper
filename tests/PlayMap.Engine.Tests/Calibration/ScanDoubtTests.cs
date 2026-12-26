using System.Globalization;
using System.Text.Json.Nodes;
using PlayMap.Core.Calibration;
using PlayMap.Core.Calibration.Scoring;
using PlayMap.Core.Geometry;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Engine.Scanning;
using Xunit.Abstractions;

namespace PlayMap.Engine.Tests.Calibration;

/// <summary>A scan says what it cannot know, and why. The tests hold the doubt and never that the picture is wrong: a flat wall's answer
/// is a draw of the noise, and some draws are right on the wall by luck. Only what no scan can see is held to be wrong, on one draw.</summary>
public sealed class ScanDoubtTests(TruthFixture scans, ITestOutputHelper output) : IClassFixture<TruthFixture>
{
    private string[] DoubtOf(TruthCase of)
    {
        var scan = scans.Scan(of);
        var solved = scan.Solution.Projectors[0];
        var j = solved.Judgement!;
        output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"{of.Set}{(of.IntoModel ? " into the model" : "")}: shared {j.SharedPx:0.000} px over {j.Tiles} tiles; on the wall {j.WallPx:0.00}, nearer {j.NearerPx:0.00}, by the zoom {j.ZoomPx:0.00} px; fit {solved.RmsPx:0.000}"));
        output.WriteLine($"  {new TruthJudge(of.Set).Judge(scan.Solution, of.IntoModel)}");
        output.WriteLine($"  {solved.Words}");
        Assert.NotNull(solved.Doubt);
        // What the doubt says is in the words everybody reads.
        foreach (var d in solved.Doubt)
        {
            Assert.Contains(d.Words, solved.Words, StringComparison.Ordinal);
            Assert.Contains(d.Words, scan.Solution.Words, StringComparison.Ordinal);
        }
        if (solved.Doubt.Count == 0)
            Assert.DoesNotContain("in doubt", scan.Solution.Words, StringComparison.Ordinal);
        return [.. solved.Doubt.Select(d => d.Reason)];
    }

    /// <summary>The room nearly as bright as the projector and more noise than a small sensor's: still no doubt, for there is none due.</summary>
    [Theory]
    [InlineData("box", false)]
    [InlineData("box", true)]
    [InlineData("curve", false)]
    [InlineData("curve", true)]
    [InlineData("box-lens", false)]
    [InlineData("box-lens", true)]
    public void ABrightRoomAloneIsNoDoubt(string set, bool intoModel) =>
        Assert.Empty(DoubtOf(new TruthCase(set) { IntoModel = intoModel, Room = TruthRoom.Harsh }));

    /// <summary>Three draws of the noise. Through a camera nobody calibrated the third does not solve at all, so two are asked.</summary>
    [Theory]
    [InlineData(1UL, true)]
    [InlineData(2UL, true)]
    [InlineData(3UL, true)]
    [InlineData(1UL, false)]
    [InlineData(2UL, false)]
    public void AFlatWallAloneTellsNoZoom(ulong draw, bool calibrated) =>
        Assert.Equal(calibrated ? [ScanDoubt.Zoom] : [ScanDoubt.Camera, ScanDoubt.Zoom],
            DoubtOf(new TruthCase("flat") { Room = TruthRoom.Lit, Seed = draw, Calibrated = calibrated }));

    [Fact]
    public void AWallMetSquarelyTellsNoZoomEvenIntoTheModel()
    {
        var scan = new TruthCase("square") { IntoModel = true };
        Assert.Equal([ScanDoubt.Zoom], DoubtOf(scan));
        Assert.EndsWith("The projector meets the wall too squarely: measure its distance or its zoom",
            scans.Scan(scan).Solution.Projectors[0].Doubt![0].Words, StringComparison.Ordinal);
    }

    /// <summary>Its zoom is as loose as a flat wall's, and neither is called a flat wall.</summary>
    [Theory]
    [InlineData("box")]
    [InlineData("curve")]
    public void ACameraNobodyMeasuredIsAlwaysADoubt(string set) =>
        Assert.Equal([ScanDoubt.Camera], DoubtOf(new TruthCase(set) { Calibrated = false }));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACameraKnockedHalfWayIsADoubt(bool intoModel) =>
        Assert.Equal([ScanDoubt.Disagrees], DoubtOf(new TruthCase("box") { RowsOf = "box-moved", IntoModel = intoModel }));

    [Theory]
    [InlineData("box")]
    [InlineData("curve")]
    public void ALensShiftNobodyTypedIsADoubtWithoutAModel(string set) =>
        Assert.Equal([ScanDoubt.Disagrees], DoubtOf(new TruthCase(set) { ShiftTold = false }));

    /// <summary>One plane cannot tell the shift, so a solve into the model holds the one it was given, wrong as it is.</summary>
    [Fact]
    public void AFlatWallsLensShiftNobodyTypedIsADoubtEvenIntoTheModel() =>
        Assert.Equal([ScanDoubt.Disagrees], DoubtOf(new TruthCase("flat") { IntoModel = true, ShiftTold = false }));

    /// <summary>The photographed box through its bent lens, with the lens typed wrong: all of it left out is seen, and part of it is not.</summary>
    [Theory]
    [InlineData("straight", ScanDoubt.Disagrees)]
    [InlineData("p2 left out", "")]
    [InlineData("p2 turned", "")]
    public void OnlyABadlyWrongLensIsADoubt(string typed, string doubt) =>
        Assert.Equal(doubt.Length > 0 ? [doubt] : [], DoubtOf(new TruthCase("box-lens")
        {
            LensTyped = typed switch
            {
                "straight" => LensDistortion.None,
                "p2 turned" => new LensDistortion(-0.12, 0.02, 0.005, 0.004, 0),
                _ => new LensDistortion(-0.12, 0.02, 0.005, 0, 0),
            },
        }));

    // ---- worked out and not photographed ----

    private static readonly DeviceView Above = Camera(0.3, 1.9, 4.4), Beside = Camera(-1.4, 1.1, 4.4), Lens = Projector(0.3, 1.1, 4.4);

    private static DeviceView Camera(double x, double y, double z, double fov = 50) =>
        new(Intrinsics.FromFieldOfView(320, 240, fov), LensDistortion.None, Pose.LookAt(new Vec3d(x, y, z), new Vec3d(0, 1.4, 0), Vec3d.UnitY));

    private static DeviceView Projector(double x, double y, double z, double shiftX = 0, double shiftY = 0, double aimX = 0) =>
        new(Intrinsics.FromThrowRatio(256, 160, 1.374, shiftX, shiftY), LensDistortion.None, Pose.LookAt(new Vec3d(x, y, z), new Vec3d(aimX, 1.4, 0), Vec3d.UnitY));

    /// <summary>The projector as the project has it: no lens shift, and a zoom 7 % from its own.</summary>
    private static ComputedDevice Typed(DeviceView projector) => new(projector, projector with { Intrinsics = Intrinsics.FromThrowRatio(256, 160, 1.278) });

    /// <summary>A camera told a zoom that is not its own.</summary>
    private static ComputedDevice Zoomed(DeviceView camera, double by) =>
        new(camera, camera with { Intrinsics = camera.Intrinsics with { Fx = camera.Intrinsics.Fx * by, Fy = camera.Intrinsics.Fy * by } });

    private static DeviceView Moved(DeviceView device, double x, double y) => device with { Pose = device.Pose with { Position = device.Pose.Position + new Vec3d(x, y, 0) } };

    private string[] DoubtOf(ComputedScan of, out TruthVerdict verdict)
    {
        var scan = of.Solve();
        verdict = of.Judge().Judge(scan, of.Model is not null);
        var p = scan.Projectors[0];
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{verdict}; {p.Judgement}"));
        output.WriteLine($"  {scan.Words}");
        Assert.NotEmpty(ScanDoubt.GivenIn(scan.Words));
        return [.. p.Doubt!.Select(d => d.Reason)];
    }

    public static TheoryData<string> Unseen => ["shift up, camera above", "shift sideways, camera beside", "projector knocked, camera beside", "projector knocked, camera above, into the model",
        "camera above lifted, into the model", "camera beside lifted", "camera not where the stage has it", "camera's zoom 2 % off",
        "shift on a wall, into the wall"];

    /// <summary>What a scan from one place cannot see, most on the photographed box and each past the half pixel: the answer is wrong, the
    /// fit is as good as a right one's and there is no doubt. docs/MAPPING.md names every one of them; one that starts to be seen moves
    /// there. What a person can check, the scan says it took as given.</summary>
    [Theory]
    [MemberData(nameof(Unseen))]
    public void WhatNoScanCanSeeIsNamedInThePapersAndNotInTheDoubt(string what)
    {
        MeshData box = ComputedScan.Photographed("box"), wall = ComputedScan.Photographed("flat");
        ComputedDevice above = new(Above, Above), beside = new(Beside, Beside), projector = Typed(Lens);
        var scan = what switch
        {
            "shift up, camera above" => new ComputedScan(box, above, Typed(Projector(0.3, 1.1, 4.4, shiftY: 0.05))),
            "shift sideways, camera beside" => new ComputedScan(box, beside, Typed(Projector(0.3, 1.1, 4.4, shiftX: 0.1))),
            "projector knocked, camera beside" => new ComputedScan(box, beside, projector with { ForRows = Moved(Lens, 0.04, 0) }),
            "projector knocked, camera above, into the model" => new ComputedScan(box, above, projector with { ForRows = Moved(Lens, 0.04, 0) }) { Model = box },
            "camera above lifted, into the model" => new ComputedScan(box, above with { ForRows = Moved(Above, 0, 0.04) }, projector) { Model = box },
            "camera beside lifted" => new ComputedScan(box, beside with { ForRows = Moved(Beside, 0, 0.04) }, projector),
            "camera not where the stage has it" => new ComputedScan(box, new(Beside, Moved(Beside, 0, 0.04)), projector) { Model = box },
            "shift on a wall, into the wall" => new ComputedScan(wall, beside, Typed(Projector(0, 0.1, 4.4, shiftY: 0.1))) { Model = wall },
            _ => new ComputedScan(box, Zoomed(Beside, 1.02), projector),
        };
        Assert.Empty(DoubtOf(scan, out var verdict));
        Assert.False(verdict.Right, verdict.ToString());
    }

    /// <summary>What the answer does not fit is small, and it runs smoothly across the picture, as noise does not. The same scan told the truth
    /// leaves nothing that does.</summary>
    [Theory]
    [InlineData(false, 1.02)]
    [InlineData(true, 1.05)]
    public void WhatRunsSmoothlyAcrossThePictureIsADoubtBelowHalfAPixel(bool above, double told)
    {
        var curve = ComputedScan.Curved(3.5, 3);
        var camera = above ? Above : Beside;
        for (var draw = 1UL; draw <= 2; draw++)
        {
            var wrong = new ComputedScan(curve, Zoomed(camera, told), Typed(Lens)) { Model = curve, Seed = draw };
            Assert.Equal([ScanDoubt.Disagrees], DoubtOf(wrong, out var verdict));
            Assert.False(verdict.Right, verdict.ToString());
            var p = wrong.Solve().Projectors[0];
            Assert.Contains("runs smoothly across the picture", p.Doubt![0].Words, StringComparison.Ordinal);
            Assert.InRange(p.Judgement!.NearerPx, 0, 0.5);
            Assert.Empty(DoubtOf(new ComputedScan(curve, new(camera, camera), Typed(Lens)) { Model = curve, Seed = draw }, out verdict));
            Assert.True(verdict.PictureP95 <= TruthVerdict.PictureMark && verdict.NearerP95 <= TruthVerdict.NearerMark, verdict.ToString());
        }
    }

    /// <summary>A shift the solve held is named by every scan that held it, one into the model as well, and by none that found it.</summary>
    [Theory]
    [InlineData("flat", 0, "where the camera stands and aims, no lens shift for P0, as none is typed — ")]
    [InlineData("flat", 0.1, "where the camera stands and aims, the lens shift as the project holds it — ")]
    [InlineData("box", 0, "where the camera stands and aims — ")]
    public void AScanIntoTheModelNamesTheLensShiftItHeld(string set, double held, string given)
    {
        var surface = ComputedScan.Photographed(set);
        var told = Projector(0.3, 1.1, 4.4, shiftY: held);
        var scan = new ComputedScan(surface, new(Beside, Beside), new ComputedDevice(told, told)) { Model = surface }.Solve();
        Assert.Contains(given, ScanDoubt.GivenIn(scan.Words), StringComparison.Ordinal);
    }

    /// <summary>The noise makes relief of its own in the depths a scan finds, and no draw of it makes a flat wall tell its zoom.</summary>
    [Theory]
    [InlineData(0.1)]
    [InlineData(0.5)]
    public void NoDrawOfTheNoiseMakesAFlatWallTellItsZoom(double noise)
    {
        var wall = ComputedScan.Photographed("flat");
        var camera = Camera(0.4, 1.45, 4.3, 80);
        for (var draw = 1UL; draw <= 12; draw++)
        {
            var scan = new ComputedScan(wall, new(camera, camera), Typed(Projector(0.2, 2.7, 4.3))) { Noise = noise, Seed = draw };
            Assert.Equal([ScanDoubt.Zoom], DoubtOf(scan, out _));
        }
    }

    /// <summary>Three places where a flat wall comes out bent, its zoom and distance wrong, and fits: the answer is many pixels off, and it is
    /// said, for the pairs themselves are one plane's.</summary>
    [Theory]
    [InlineData("above", 0.15, 129341UL)]
    [InlineData("below", 0.15, 132449UL)]
    [InlineData("far", 0.3, 144265UL)]
    public void AFlatWallThatComesOutBentTellsNoZoom(string where, double noise, ulong draw)
    {
        DeviceView Seen(double fov, Vec3d at, Vec3d aim) => new(Intrinsics.FromFieldOfView(320, 240, fov), LensDistortion.None, Pose.LookAt(at, aim, Vec3d.UnitY));
        ComputedDevice Lit(double told, double throwRatio, Vec3d at, Vec3d aim)
        {
            var lens = new DeviceView(Intrinsics.FromThrowRatio(256, 160, throwRatio), LensDistortion.None, Pose.LookAt(at, aim, Vec3d.UnitY));
            return new(lens, lens with { Intrinsics = Intrinsics.FromThrowRatio(256, 160, throwRatio * told) });
        }
        var (camera, projector) = where switch
        {
            "above" => (Seen(54, new Vec3d(0.0026498251789797145, 2.7674537832100583, 3.2694102770327755), new Vec3d(0.33991447665346125, 1.501583483804992, 0)),
                Lit(0.96, 1.4091143653101266, new Vec3d(-0.09336147629420344, 1.822211292489019, 4.361808078376346), new Vec3d(0.174650341237859, 1.6982557054238847, 0))),
            "below" => (Seen(72, new Vec3d(-0.8035356548494574, 0.4561242789064539, 3.200796414841618), new Vec3d(0.12081888598796917, 1.1696209673613434, 0)),
                Lit(1.04, 1.3583914852547858, new Vec3d(-0.8408595776482173, 1.3974877549046272, 4.2910567178660495), new Vec3d(-0.061738569031513285, 1.1906633484193558, 0))),
            _ => (Seen(72, new Vec3d(-1.757439008104127, 1.815450642912078, 6.06688786988203), new Vec3d(0.06954541259951871, 1.4995510488752162, 0)),
                Lit(0.9, 1.6571347308041182, new Vec3d(-1.3694206451635904, 1.4853488502848236, 5.05173125463376), new Vec3d(-0.061290924558593, 1.5263839944824502, 0))),
        };
        var scan = new ComputedScan(ComputedViews.Flat, new(camera, camera), projector) { Noise = noise, Seed = draw };
        var doubt = DoubtOf(scan, out var verdict);
        Assert.False(verdict.Right, verdict.ToString());
        Assert.Equal([ScanDoubt.Zoom], doubt);
        Assert.Contains("the wall is flat", scan.Solve().Projectors[0].Doubt![0].Words, StringComparison.Ordinal);
    }

    /// <summary>A sound scan is not doubted for being read roughly, for each pair's own noise is no error they share; and what the noise
    /// carries past the mark unsaid is no more than half as far again.</summary>
    [Theory]
    [InlineData("box")]
    [InlineData("curve")]
    public void ASoundScanReadToHalfAPixelIsNotDoubted(string set)
    {
        var surface = ComputedScan.Photographed(set);
        for (var draw = 1UL; draw <= 6; draw++)
        {
            var scan = new ComputedScan(surface, new(Beside, Beside), Typed(Lens)) { Model = surface, Noise = 0.5, Seed = draw };
            var doubt = DoubtOf(scan, out var verdict);
            // Its points are as rough as the reading; the picture they place is not.
            var sound = verdict.PictureP95 <= TruthVerdict.PictureMark && verdict.NearerP95 <= TruthVerdict.NearerMark;
            var near = verdict.PictureP95 <= 1.5 * TruthVerdict.PictureMark && verdict.NearerP95 <= 1.5 * TruthVerdict.NearerMark;
            var words = $"draw {draw}: [{string.Join(", ", doubt)}], {verdict}";
            Assert.False(sound && doubt.Length > 0, words);
            Assert.True(near || doubt.Length > 0, words);
        }
    }

    /// <summary>A loose zoom on a wall that is bent is not blamed on a flat one, nor called a picture that fits, and it costs the grade.</summary>
    [Fact]
    public void ALooseZoomOnACurvedWallIsNotBlamedOnAFlatOne()
    {
        var curve = ComputedScan.Curved(3.5, 3);
        var scan = new ComputedScan(curve, Zoomed(Beside, 1.05), Typed(Lens)) { Model = curve };
        var doubt = Assert.Single(scan.Solve().Projectors[0].Doubt!);
        output.WriteLine(doubt.Words);
        Assert.Equal(ScanDoubt.Zoom, doubt.Reason);
        Assert.False(scan.Judge().Judge(scan.Solve(), true).Right);
        Assert.StartsWith("zoom and distance are not known well enough", doubt.Words, StringComparison.Ordinal);
        Assert.DoesNotContain("flat", doubt.Words, StringComparison.Ordinal);
        Assert.DoesNotContain("fits", doubt.Words, StringComparison.Ordinal);
        var asked = new ScanScoreInputs("pj_0", 0.1, 20000, 1, 1);
        Assert.Equal(("A", "C"), (CalibrationScoring.ForScan(asked).Grade, CalibrationScoring.ForScan(asked with { Doubt = [doubt] }).Grade));
    }

    /// <summary>What stands on the stage and not in its model is a doubt that says where to look, and names it before the devices, for the
    /// answer may be as good as ever.</summary>
    [Fact]
    public void ALecternTheModelHasNotIsADoubtThatSaysWhereToLook()
    {
        var box = ComputedScan.Photographed("box");
        var scan = new ComputedScan(ComputedScan.With(box, new Vec3d(-0.75, -1, 1.2), new Vec3d(-0.25, 1.3, 1.6)), new(Beside, Beside), Typed(Lens)) { Model = box };
        Assert.Equal([ScanDoubt.Disagrees], DoubtOf(scan, out var verdict));
        Assert.True(verdict.PictureP95 <= TruthVerdict.PictureMark && verdict.NearerP95 <= TruthVerdict.NearerMark, verdict.ToString());
        Assert.Contains("P0 — the picture's bottom, as the camera sees it, disagrees with the rest: something there is not in the stage's model, or else",
            scan.Solve().Words, StringComparison.Ordinal);
    }

    /// <summary>A flat wall a wide camera sees small tells its zoom no better than one that fills the picture.</summary>
    [Theory]
    [InlineData(60)]
    [InlineData(100)]
    [InlineData(120)]
    public void AFlatWallSeenSmallTellsNoZoomEither(double fov)
    {
        var camera = Camera(-1.5, 1.75, 4.8, fov);
        Assert.Equal([ScanDoubt.Zoom], DoubtOf(new ComputedScan(ComputedScan.Photographed("flat"), new(camera, camera), Typed(Projector(0.7, 1.1, 4.2))), out _));
    }

    /// <summary>Pictures that share too little of what the camera sees share no measure of how far away they are, so where the third and
    /// the fourth of a row stand beside the first two is the solve's own guess, however well each fits. The stage's model gives it.</summary>
    [Fact]
    public void AProjectorNotTiedToTheFirstHasNoDistance()
    {
        var wall = ComputedScan.Curved(8, 6);
        var camera = Camera(0, 1.6, 9, 60);
        var row = new ComputedScan(wall, new(camera, camera), [.. new[] { -3.0, -1, 1, 3 }.Select(x => Typed(Projector(x, 1, 4.5, aimX: x)))]);
        static string Reasons(ScanSolution scan) => string.Join('|', scan.Projectors.Select(p => string.Join(',', p.Doubt!.Select(d => d.Reason))));

        var alone = row.Solve();
        output.WriteLine(alone.Words);
        Assert.Equal("||distance|distance", Reasons(alone));
        // The camera and the first projector stand where they are typed, so the scan's frame is the stage's and the third's place can be asked.
        var third = row.Judge(2).Judge(alone, true, 2);
        output.WriteLine(third.ToString());
        Assert.False(third.Right, third.ToString());

        var into = (row with { Model = wall }).Solve();
        Assert.Equal("|||", Reasons(into));
        for (var j = 0; j < 4; j++)
        {
            var placed = row.Judge(j).Judge(into, true, j);
            Assert.True(placed.PictureWorst <= TruthVerdict.WorstMark && placed.PictureP95 <= TruthVerdict.PictureMark && placed.NearerP95 <= TruthVerdict.NearerMark, placed.ToString());
        }
    }

    // ---- what a scan's folder keeps ----

    [Fact]
    public void AScansFolderKeepsTheDoubtAndAnyOtherReasonAndAnOldScanWasNotJudged()
    {
        var folder = Directory.CreateTempSubdirectory("playmap-doubt-").FullName;
        try
        {
            var scan = scans.Scan(new TruthCase("flat"));
            var path = ScanArchive.Save(folder, scan);
            Assert.Equal(scan.Solution.Projectors[0].Doubt, ScanArchive.Load(folder, path)!.Solution.Projectors[0].Doubt);

            var json = Path.Combine(folder, path, "scan.json");
            void Write(Action<JsonObject> change)
            {
                var file = JsonNode.Parse(File.ReadAllText(json))!;
                change(file["projectors"]![0]!.AsObject());
                File.WriteAllText(json, file.ToJsonString());
            }
            IReadOnlyList<ScanDoubtReason>? Read() => ScanArchive.Load(folder, path)!.Solution.Projectors[0].Doubt;

            // A file from a build that knows more reasons, or from nobody known: the scan is never lost over a remark, nor swamped by one.
            var many = new JsonArray([.. Enumerable.Range(0, 40).Select(i => (JsonNode)new JsonObject { ["reason"] = "dust-on-the-lens", ["words"] = new string('x', 5000) })]);
            many.Insert(0, null);
            many.Insert(1, new JsonObject { ["words"] = "a remark with no reason" });
            Write(p => p["doubt"] = many);
            var read = Read()!;
            Assert.Equal(ScanDoubt.MostReasons, read.Count);
            Assert.All(read, d => Assert.Equal(("dust-on-the-lens", ScanDoubt.MostWords), (d.Reason, d.Words.Length)));

            Write(p => Assert.True(p.Remove("doubt")));
            Assert.Null(Read());
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
