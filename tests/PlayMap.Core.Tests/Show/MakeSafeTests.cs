using PlayMap.Core.Bus;
using PlayMap.Core.Show;
using PlayMap.Core.Wire;

namespace PlayMap.Core.Tests.Show;

/// <summary>Which lines the air may be held for while they wait, the ticket one of them has, and a hold as a function of show time.</summary>
public sealed class MakeSafeTests
{
    private static readonly SessionInfo Desk = SessionInfo.Desk("t");
    private const long Ms = 1_000_000;

    private static WireLine Line(string text)
    {
        Assert.True(WireGrammar.TryParse(text, out var line, out var error), error?.Reason);
        return line;
    }

    [Theory]
    [InlineData("PANIC")]
    [InlineData("@a1 panic")]
    [InlineData("PANIC BLACK")]
    [InlineData("PANIC RUN")]
    [InlineData("PANIC REWIND")]
    [InlineData("PANIC NEXT")]
    [InlineData("PANIC FREEZE")]
    [InlineData("PANIC SAFE")]
    [InlineData("PANIC SHUTTER")]
    [InlineData("PANIC FX-OFF")]
    [InlineData("PANIC HARD")]
    [InlineData("PANIC ON op_1 FADE 200")]
    [InlineData("PANIC FADE 0")]
    [InlineData("PANIC AT +100")]
    [InlineData("PANIC HERE")]
    [InlineData("BLACKOUT ON")]
    [InlineData("BLACKOUT toggle")]
    [InlineData("@a1 BLACKOUT 1")]
    [InlineData("FREEZE ON")]
    [InlineData("FREEZE TOGGLE")]
    [InlineData("MASTER 0")]
    [InlineData("MASTER 0.0 FADE 500")]
    [InlineData("DEVICE SHUTTER Left CLOSE")]
    [InlineData("DEVICE SHUTTER dv_1 closed")]
    public void TheAirIsHeldForALineThatTakesTheRoomToDarkOrStillness(string text) => Assert.True(MakeSafe.Holds(Line(text)));

    [Theory]
    [InlineData("PANIC CLEAR")]
    [InlineData("PANIC OFF")]
    [InlineData("PANIC SET ALL BLACK")]
    [InlineData("PANIC nonsense")]
    [InlineData("BLACKOUT")]
    [InlineData("BLACKOUT OFF")]
    [InlineData("BLACKOUT 0")]
    [InlineData("FREEZE OFF")]
    [InlineData("MASTER")]
    [InlineData("MASTER 0.5")]
    [InlineData("MASTER 100")]
    [InlineData("DEVICE SHUTTER Left OPEN")]
    [InlineData("DEVICE SHUTTER CLOSE")]
    [InlineData("DEVICE POWER Left OFF CONFIRM")]
    [InlineData("CONTROL INJECT midi pad 1 127")]
    [InlineData("MACRO RUN panic")]
    [InlineData("APPROVE ap1")]
    [InlineData("STATE")]
    [InlineData("NONSENSE ON")]
    public void NotForAWayBackAPlanAnUnknownWordOrALineAtSecondHand(string text) => Assert.False(MakeSafe.Holds(Line(text)));

    /// <summary>A Patterns desk tells its black without asking for an answer: a fact kept apart from the node's own blackout.</summary>
    [Fact]
    public void NotForAPatternsDesksOwnBlack() => Assert.False(MakeSafe.Holds(Line("BLACKOUT 1")));

    [Fact]
    public void AHoldIsLaidOnlyForALineThatStillWaits()
    {
        using var waits = new HeldLine(Line("PANIC"), Desk);
        Assert.True(waits.IsWaiting);
        Assert.True(waits.TryLay());
        Assert.False(waits.TryLay());
        waits.Begin();
        Assert.False(waits.IsOver);
        waits.Dispose();
        waits.Dispose();
        Assert.True(waits.IsOver);

        using var begun = new HeldLine(Line("PANIC"), Desk);
        begun.Begin();
        Assert.False(begun.TryLay());

        var over = new HeldLine(Line("PANIC"), Desk);
        over.Dispose();
        over.Begin();
        Assert.False(over.TryLay());
        Assert.True(over.IsOver);
    }

    [Fact]
    public void AReaderHoldsAtMostSoManyLinesAndNoneOnceItHasEnded()
    {
        var tickets = new HeldTickets(2);
        Assert.Null(tickets.Hear(Line("PING 5"), Desk));
        var a = tickets.Hear(Line("PANIC"), Desk);
        var b = tickets.Hear(Line("BLACKOUT ON"), Desk);
        Assert.Null(tickets.Hear(Line("PANIC"), Desk));
        Assert.Equal(2, tickets.Open);
        a!.Dispose();
        a.Dispose();
        Assert.Equal(1, tickets.Open);
        var c = tickets.Hear(Line("PANIC"), Desk);
        tickets.Dispose();
        Assert.True(b!.IsOver && c!.IsOver);
        Assert.Equal(0, tickets.Open);
        Assert.Null(tickets.Hear(Line("PANIC"), Desk));
    }

    /// <summary>A line that only keeps the picture never shuts out one that darkens the room: the oldest such ticket gives it its place, and
    /// its line still runs in its turn.</summary>
    [Theory]
    [InlineData("PANIC HARD")]
    [InlineData("BLACKOUT ON")]
    [InlineData("MASTER 0")]
    [InlineData("DEVICE SHUTTER left CLOSE")]
    public void AFullReaderGivesADarkLineTheOldestStillOnesPlace(string dark)
    {
        using var tickets = new HeldTickets(3);
        var first = tickets.Hear(Line("PANIC"), Desk)!;
        var still = new[] { "FREEZE ON", "PANIC FREEZE" }.Select(l => tickets.Hear(Line(l), Desk)!).ToArray();
        Assert.Null(tickets.Hear(Line("FREEZE TOGGLE"), Desk));
        Assert.Null(tickets.Hear(Line("PANIC FX-OFF"), Desk));
        var taken = tickets.Hear(Line(dark), Desk);
        Assert.NotNull(taken);
        Assert.Equal((false, true, false, false), (first.IsOver, still[0].IsOver, still[1].IsOver, taken.IsOver));
        Assert.Equal(3, tickets.Open);
        Assert.NotNull(tickets.Hear(Line(dark), Desk));
        Assert.True(still[1].IsOver);
        // Nothing but dark lines hold now: past the most, one more has its turn like any other.
        Assert.Null(tickets.Hear(Line(dark), Desk));
        Assert.Equal(3, tickets.Open);
    }

    [Fact]
    public void ADarkHoldComesDownStaysAndComesBackAndMovesWithTheClock()
    {
        var hold = AirHold.Dark(["op_1"], false, 1000 * Ms, 200 * Ms, silent: true);
        Assert.Equal(1f, hold.Level(1000 * Ms));
        Assert.Equal(0.5f, hold.Level(1100 * Ms));
        Assert.Equal(0f, hold.Level(1200 * Ms));
        Assert.Equal(0f, hold.Level(9000 * Ms));
        Assert.False(hold.IsUp(9000 * Ms));
        var up = hold with { Up = new AirFade(0, 1, 2000 * Ms, 500 * Ms) };
        Assert.Equal(0f, up.Level(1999 * Ms));
        Assert.Equal(0.5f, up.Level(2250 * Ms));
        Assert.True(up.Lies(2499 * Ms));
        Assert.True(up.IsUp(2500 * Ms));
        Assert.False(up.Lies(1000 * Ms));
        var stepped = up.Stepped(-700 * Ms);
        Assert.Equal(0.5f, stepped.Level(400 * Ms));
        Assert.Equal(0.5f, stepped.Level(1550 * Ms));
        Assert.True(stepped.IsUp(1800 * Ms));
    }

    [Fact]
    public void AHoldOverEveryOutputTakesInOneAddedLater()
    {
        var some = AirHold.Dark(["op_1"], false, 0, 0, silent: false);
        Assert.True(some.Covers("op_1"));
        Assert.False(some.Covers("op_9"));
        var every = AirHold.Kept([], true, 0);
        Assert.True(every.Covers("op_9"));
        Assert.True(every.Still);
        Assert.Equal(1f, every.Level(5));
        var others = AirHold.Dark(["op_1"], true, 0, 0, silent: false);
        Assert.False(others.Covers("op_1"));
        Assert.True(others.Covers("op_9"));
    }
}
