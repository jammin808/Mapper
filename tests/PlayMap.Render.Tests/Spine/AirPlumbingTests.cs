using PlayMap.Core.Gpu;
using PlayMap.Core.Model;
using PlayMap.Render.Engine;

namespace PlayMap.Render.Tests.Spine;

/// <summary>The air path end to end on llvmpipe: with no levels the output's codes are the picture's own (a gain of one changes no
/// byte); a gain of 0.5 halves one output and leaves the other; a hold keeps one output's last picture while the other moves on; an
/// override shows its source on its output only; and the packages' passes run at their three points in their order, none of them
/// in a blackout but the frame's end.</summary>
[Collection("gpu")]
public sealed class AirPlumbingTests(BackendFixture backends)
{
    private const int W = 32;
    private const int H = 18;

    private sealed class Levels(float gain = 1, string? holdOutput = null, string? overrideOutput = null, SourceRef? safe = null, bool waits = false) : IAirLevels
    {
        public float Gain(string outputId, long leaderNs) => outputId == "op1" ? gain : 1f;

        public SourceRef? Override(string outputId, long leaderNs) => outputId == overrideOutput ? safe : null;

        public bool Hold(string outputId, long leaderNs) => outputId == holdOutput;

        public bool Keeps(string outputId, long leaderNs) => outputId == holdOutput && !waits;
    }

    private sealed class RawOn(string output, SourceRef source) : IRawOutputs
    {
        public SourceRef? For(string outputId) => outputId == output ? source : null;
    }

    private sealed class CountingPass(string name, int order, List<string> said) : IFramePass
    {
        public string Name => name;

        public int Order => order;

        public GpuTexture Picture(in PassFrame frame, Output output, GpuTexture picture)
        {
            said.Add($"{name} picture {output.Id}");
            return picture;
        }

        public void Final(in PassFrame frame, Output output, RenderTarget final) => said.Add($"{name} final {output.Id}");

        public void FrameEnd(in PassFrame frame) => said.Add($"{name} end {(frame.Blackout ? "black" : "show")}");

        public void Dispose()
        {
            // Holds no GPU object.
        }
    }

    private static Project Two(string first, string second) =>
        Scene.Project([], [Scene.SourceOutput("op1", SourceRef.Solid(first), W, H), Scene.SourceOutput("op2", SourceRef.Solid(second), W, H)]);

    /// <summary>Renders frames and answers each output's middle pixel after the last one.</summary>
    private ((int R, int G, int B) One, (int R, int G, int B) Two, byte[] Raw) Render(params FrameInputs[] frames) => backends.Run(leg =>
    {
        using var engine = new RenderEngine(leg.Device, new RenderEngineOptions(Dither: false, GpuTiming: false));
        foreach (var f in frames)
            engine.Render(f);
        var one = new byte[W * H * 4];
        var two = new byte[W * H * 4];
        Assert.True(engine.ReadOutput("op1", one));
        Assert.True(engine.ReadOutput("op2", two));
        Assert.Empty(leg.TakeErrors());
        return (Pixels.At(one, W, W / 2, H / 2), Pixels.At(two, W, W / 2, H / 2), one);
    });

    [Fact]
    public void WithNoLevelsTheCodesAreThePicturesOwnAndAGainOfOneChangesNoByte()
    {
        var project = Two("#C86432", "#3C78B4");
        var bare = Render(Scene.Inputs(project));
        var one = Render(Scene.Inputs(project) with { Levels = new Levels(gain: 1) });

        Assert.Equal((200, 100, 50), bare.One);
        Assert.Equal((60, 120, 180), bare.Two);
        Assert.Equal(bare.Raw, one.Raw);
    }

    [Fact]
    public void AGainOfAHalfHalvesOneOutputAndLeavesTheOther()
    {
        var got = Render(Scene.Inputs(Two("#C86432", "#3C78B4")) with { Levels = new Levels(gain: 0.5f) });

        Pixels.Near((100, 50, 25), got.One, 1, "op1 at half");
        Assert.Equal((60, 120, 180), got.Two);
        var black = Render(Scene.Inputs(Two("#FFFFFF", "#FFFFFF")) with { Levels = new Levels(gain: 0) });
        Assert.Equal((0, 0, 0), black.One);
    }

    [Fact]
    public void AHoldKeepsOneOutputsLastPictureWhileTheOtherMovesOn()
    {
        var got = Render(
            Scene.Inputs(Two("#FF0000", "#FF0000"), 1),
            Scene.Inputs(Two("#0000FF", "#0000FF"), 1.1) with { Levels = new Levels(holdOutput: "op1") });

        Assert.Equal((255, 0, 0), got.One);
        Assert.Equal((0, 0, 255), got.Two);
    }

    /// <summary>The freeze is a hold like the air's own: whatever darkens a moving output darkens a frozen one, and what it keeps is the
    /// picture, never the gain it was drawn at.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFrozenOutputIsDarkenedByTheAirsGainAndComesBackAsItWas(bool freeze)
    {
        FrameInputs Lit(string color, double seconds) => Scene.Inputs(Two(color, color), seconds);
        FrameInputs Still(string color, double seconds, float gain) => freeze
            ? Lit(color, seconds) with { Freeze = true, Levels = new Levels(gain) }
            : Lit(color, seconds) with { Levels = new Levels(gain, holdOutput: "op1") };

        var dark = Render(Lit("#FF0000", 1), Still("#0000FF", 1.1, 1), Still("#0000FF", 1.2, 0));
        Assert.Equal((0, 0, 0), dark.One);
        Pixels.Near((128, 0, 0), Render(Lit("#FF0000", 1), Still("#0000FF", 1.1, 1), Still("#0000FF", 1.2, 0.5f)).One, 1, "frozen at half");
        Assert.Equal((255, 0, 0), Render(Lit("#FF0000", 1), Still("#0000FF", 1.1, 0), Still("#0000FF", 1.2, 1)).One);

        // The hold that begins on a dark output keeps the picture, not the dark.
        var back = Render(Lit("#FF0000", 1) with { Levels = new Levels(gain: 0) }, Still("#0000FF", 1.1, 0), Still("#00FF00", 1.2, 1));
        Assert.Equal((0, 0, 255), back.One);
        // A gain that has not moved redraws nothing: the frozen codes are the picture's own.
        Assert.Equal(Render(Lit("#C86432", 1)).Raw, Render(Lit("#C86432", 1), Still("#C86432", 1.1, 1), Still("#C86432", 1.2, 1)).Raw);
        // A blackout's own black is what a freeze under it keeps.
        Assert.Equal((0, 0, 0), Render(Lit("#FF0000", 1) with { Blackout = true }, Still("#0000FF", 1.1, 1)).One);
    }

    private static readonly (int, int, int) Red = (255, 0, 0);
    private static readonly (int, int, int) Green = (0, 255, 0);
    private static readonly (int, int, int) Blue = (0, 0, 255);
    private static readonly (int, int, int) Black = (0, 0, 0);

    /// <summary>Frame n of a show whose two outputs have one colour.</summary>
    private static FrameInputs Show(int n, string colour) => Scene.Inputs(Two(colour, colour), 1 + n / 10.0);

    private static FrameInputs Frozen(int n, string colour) => Show(n, colour) with { Freeze = true };

    /// <summary>The frame of a freeze's own picture is drawn whatever the output kept until then: the picture of a freeze let go of with no
    /// frame drawn since, the one a waiting line held through, or one shown in full of a show that has moved on.</summary>
    [Fact]
    public void AFreezesOwnPictureIsDrawnWhateverTheOutputHeldBefore()
    {
        FrameInputs Own(int n, string colour) => Frozen(n, colour) with { Take = new FrozenTake(["op1", "op2"], null) };
        FrameInputs Waits(int n, string colour) => Show(n, colour) with { Levels = new Levels(holdOutput: "op1", waits: true) };

        Assert.Equal(Green, Render(Show(0, "#FF0000"), Frozen(1, "#FF0000"), Own(2, "#00FF00"), Frozen(3, "#0000FF")).One);
        Assert.Equal(Green, Render(Show(0, "#FF0000"), Own(1, "#FF0000"), Waits(2, "#00FF00"), Own(3, "#00FF00"), Frozen(4, "#0000FF")).One);
        Assert.Equal(Green, Render(Show(0, "#FF0000"), Own(1, "#00FF00"), Frozen(2, "#0000FF")).One);
        // Under a dark air it is taken in full, and shown when the light is back.
        var dark = new Levels(gain: 0);
        Assert.Equal(Black, Render(Show(0, "#FF0000"), Frozen(1, "#FF0000"), Own(2, "#00FF00") with { Levels = dark }).One);
        Assert.Equal(Green, Render(Show(0, "#FF0000"), Frozen(1, "#FF0000"), Own(2, "#00FF00") with { Levels = dark }, Frozen(3, "#0000FF")).One);
    }

    /// <summary>Two freezes with no frame between them, the first output let go of since: the second's own frame draws the show of its turn,
    /// in which the first output was frozen, so that output shows nothing of it.</summary>
    [Fact]
    public void AnOutputLetGoOfSinceShowsNothingOfAFreezesOwnFrame()
    {
        var got = Render(Show(0, "#FF0000"),
            Show(1, "#00FF00") with { Levels = new Levels(holdOutput: "op2"), Take = new FrozenTake(["op2"], new Levels(holdOutput: "op1")) });

        Assert.Equal((Red, Green), (got.One, got.Two));
    }

    /// <summary>What lies over a frozen output, a blackout or a scan's own frame, leaves the picture it keeps: once it goes the air is
    /// frozen and nothing else, and that picture is what the output shows. A freeze that began under the blackout keeps its black.</summary>
    [Fact]
    public void ABlackoutOrARawFrameOverAFrozenOutputGivesItsPictureBack()
    {
        FrameInputs Out(int n, string colour, bool frozen = true) => Show(n, colour) with { Freeze = frozen, Blackout = true };
        FrameInputs Raw(int n, string colour, bool frozen = true) => Show(n, colour) with { Freeze = frozen, Raw = new RawOn("op1", SourceRef.Solid("#C8C8C8")) };

        Assert.Equal(Black, Render(Show(0, "#FF0000"), Frozen(1, "#0000FF"), Out(2, "#0000FF")).One);
        Assert.Equal(Red, Render(Show(0, "#FF0000"), Frozen(1, "#0000FF"), Out(2, "#0000FF"), Out(3, "#0000FF"), Frozen(4, "#0000FF")).One);
        Pixels.Near((128, 0, 0), Render(Show(0, "#FF0000"), Frozen(1, "#0000FF"), Out(2, "#0000FF"),
            Frozen(3, "#0000FF") with { Levels = new Levels(gain: 0.5f) }).One, 1, "at half after the blackout");
        Assert.Equal((200, 200, 200), Render(Show(0, "#FF0000"), Frozen(1, "#0000FF"), Raw(2, "#0000FF")).One);
        Assert.Equal(Red, Render(Show(0, "#FF0000"), Frozen(1, "#0000FF"), Raw(2, "#0000FF"), Raw(3, "#0000FF"), Frozen(4, "#0000FF")).One);
        Assert.Equal(Red, Render(Show(0, "#FF0000"), Frozen(1, "#0000FF"), Raw(2, "#0000FF"), Out(3, "#0000FF"), Frozen(4, "#0000FF")).One);

        // Let go of under it, and taken hold of again: the black the new freeze met, and never the old picture.
        Assert.Equal(Black, Render(Show(0, "#FF0000"), Frozen(1, "#0000FF"), Out(2, "#0000FF", frozen: false), Out(3, "#0000FF"), Frozen(4, "#0000FF")).One);
        Assert.Equal(Black, Render(Show(0, "#FF0000"), Frozen(1, "#0000FF"), Out(2, "#0000FF"),
            Out(3, "#0000FF") with { Take = new FrozenTake(["op1", "op2"], null) }, Frozen(4, "#0000FF")).One);
        Assert.Equal(Blue, Render(Show(0, "#FF0000"), Frozen(1, "#0000FF"), Out(2, "#0000FF"), Show(3, "#0000FF")).One);
    }

    /// <summary>A freeze whose picture was still to be drawn when a blackout came: it is taken in full and nothing is lit.</summary>
    [Fact]
    public void AFreezesPictureIsTakenInTheDarkUnderABlackoutThatCameAfterIt()
    {
        FrameInputs Dark(int n, string colour) => Frozen(n, colour) with { Take = new FrozenTake(["op1", "op2"], null) { Dark = true } };
        FrameInputs Out(int n, string colour) => Frozen(n, colour) with { Blackout = true };

        Assert.Equal((Black, Black), Pair(Show(0, "#FF0000"), Dark(1, "#00FF00")));
        Assert.Equal((Black, Black), Pair(Show(0, "#FF0000"), Dark(1, "#00FF00"), Out(2, "#0000FF")));
        Assert.Equal((Green, Green), Pair(Show(0, "#FF0000"), Dark(1, "#00FF00"), Out(2, "#0000FF"), Frozen(3, "#0000FF")));

        ((int, int, int), (int, int, int)) Pair(params FrameInputs[] frames)
        {
            var got = Render(frames);
            return (got.One, got.Two);
        }
    }

    /// <summary>An output that was off as the air let go of its picture keeps none: switched on under another freeze it draws the show once,
    /// as a new output does. Off and on within one freeze it shows what it kept.</summary>
    [Fact]
    public void AnOutputThatWasOffKeepsNoPictureOfAFreezeThatHasEnded()
    {
        FrameInputs Off(FrameInputs f) => f with { Project = f.Project with { Outputs = [f.Project.Outputs[0] with { Enabled = false }, f.Project.Outputs[1]] } };

        Assert.Equal(Red, Render(Show(0, "#FF0000"), Frozen(1, "#0000FF"), Off(Frozen(2, "#0000FF")), Frozen(3, "#0000FF")).One);
        Assert.Equal(Green, Render(Show(0, "#FF0000"), Frozen(1, "#0000FF"), Off(Show(2, "#0000FF")), Off(Frozen(3, "#0000FF")), Frozen(4, "#00FF00")).One);
        Assert.Equal(Green, Render(Show(0, "#FF0000"), Frozen(1, "#0000FF"), Off(Frozen(2, "#0000FF")),
            Off(Frozen(3, "#0000FF")) with { Take = new FrozenTake(["op1", "op2"], null) }, Frozen(4, "#00FF00")).One);
        // Off before the only freeze: what it last showed is long gone.
        Assert.Equal(Green, Render(Show(0, "#FF0000"), Off(Show(1, "#0000FF")), Off(Frozen(2, "#0000FF")), Frozen(3, "#00FF00")).One);
    }

    [Fact]
    public void AnOverrideShowsItsSourceOnItsOutputOnly()
    {
        var got = Render(Scene.Inputs(Two("#C86432", "#3C78B4")) with { Levels = new Levels(overrideOutput: "op2", safe: SourceRef.Solid("#00FF00")) });

        Assert.Equal((200, 100, 50), got.One);
        Assert.Equal((0, 255, 0), got.Two);
    }

    [Fact]
    public void PassesRunAtTheirPointsInTheirOrderAndOnlyTheFramesEndInABlackout()
    {
        var said = new List<string>();
        var project = Two("#C86432", "#3C78B4");
        using var late = new CountingPass("late", 20, said);
        using var early = new CountingPass("early", 10, said);
        Render(Scene.Inputs(project) with { Passes = [late, early] });

        Assert.Equal(
            ["early picture op1", "late picture op1", "early final op1", "late final op1",
             "early picture op2", "late picture op2", "early final op2", "late final op2",
             "early end show", "late end show"],
            said);

        said.Clear();
        Render(Scene.Inputs(project) with { Passes = [late, early], Blackout = true });
        Assert.Equal(["early end black", "late end black"], said);
    }
}
