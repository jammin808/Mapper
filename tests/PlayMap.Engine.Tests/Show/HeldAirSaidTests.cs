using System.Text.Json;
using PlayMap.Core.Model;
using PlayMap.Core.Show;
using PlayMap.Core.Wire;

namespace PlayMap.Engine.Tests.Show;

/// <summary>Why the room is dark while a line waits, as every reader has it: STATE's <c>air.held</c>, the context's Show item, the headline
/// a deck shows, and the journal. The air's own facts say nothing of it, and nothing says it once nothing holds.</summary>
public sealed class HeldAirSaidTests
{
    private static async Task<HeldLine> HeldAsync(ShowRig rig, string line)
    {
        Assert.True(WireGrammar.TryParse(line, out var parsed, out var error), error?.Reason);
        var ticket = new HeldLine(parsed, ShowRig.Remote);
        rig.Engine.Hear(ticket);
        await PassAsync(rig, 1);
        await PassAsync(rig, MakeSafe.TurnWaitMs);
        return ticket;
    }

    private static async Task PassAsync(ShowRig rig, double ms)
    {
        rig.Advance(ms);
        await rig.Ticked();
    }

    private static JsonElement State(ShowRig rig)
    {
        using var state = JsonDocument.Parse(rig.Engine.State().Json);
        return state.RootElement.Clone();
    }

    private static JsonElement Held(ShowRig rig) => State(rig).GetProperty("air").GetProperty("held");

    private static (string? Light, string? Words) ShowItem(ShowRig rig)
    {
        using var context = JsonDocument.Parse(rig.Engine.Context());
        var show = context.RootElement.GetProperty("items").EnumerateArray().First();
        Assert.Equal("show", show.GetProperty("id").GetString());
        return (show.GetProperty("light").GetString(), show.GetProperty("state").GetString());
    }

    private static ShowRig Two()
    {
        var p = ShowRig.OneScreen();
        return new ShowRig(p with { Outputs = p.Outputs.Add(p.Outputs[0] with { Id = "op_2", Name = "Right" }) });
    }

    [Fact]
    public async Task AHeldRoomIsSaidUntilTheLightIsBack()
    {
        await using var rig = Two();
        Assert.Equal(JsonValueKind.Null, Held(rig).ValueKind);
        using var still = await HeldAsync(rig, "FREEZE ON");
        Assert.Equal(("held still, waiting for its turn", "still", "all"),
            (Held(rig).GetProperty("words").GetString(), Held(rig).GetProperty("kind").GetString(), Held(rig).GetProperty("outputs").GetString()));
        Assert.StartsWith("HELD STILL · ", State(rig).GetProperty("headline").GetString(), StringComparison.Ordinal);
        still.Dispose();
        await PassAsync(rig, 1);
        await PassAsync(rig, 1_000);
        Assert.Equal(JsonValueKind.Null, Held(rig).ValueKind);

        var before = rig.Engine.Services.Wall.UnixMs;
        using var one = await HeldAsync(rig, "PANIC ON op_2 FADE 0");
        await PassAsync(rig, 1);
        var held = Held(rig);
        Assert.Equal(["words", "line", "by", "since", "lines", "outputs", "kind", "stage"], held.EnumerateObject().Select(p => p.Name));
        Assert.Equal(("held dark, waiting for its turn", "PANIC ON op_2 FADE 0", "Remote desk", 1, "dark", "waiting"),
            (held.GetProperty("words").GetString(), held.GetProperty("line").GetString(), held.GetProperty("by").GetString(), held.GetProperty("lines").GetInt32(),
                held.GetProperty("kind").GetString(), held.GetProperty("stage").GetString()));
        Assert.Equal("[\"op_2\"]", held.GetProperty("outputs").GetRawText());
        Assert.InRange(held.GetProperty("since").GetInt64(), before, before + MakeSafe.TurnWaitMs + 1);
        Assert.Equal(("amber", "held dark, waiting for its turn: PANIC ON op_2 FADE 0 by Remote desk"), ShowItem(rig));
        Assert.StartsWith("HELD DARK · ", State(rig).GetProperty("headline").GetString(), StringComparison.Ordinal);
        Assert.Equal(JsonValueKind.Null, State(rig).GetProperty("air").GetProperty("panic").ValueKind);

        // Its line is refused: the words say its turn is over until the light is back.
        one.Dispose();
        await PassAsync(rig, 1);
        await PassAsync(rig, 300);
        Assert.Equal(("held dark, its line has run", "ending"), (Held(rig).GetProperty("words").GetString(), Held(rig).GetProperty("stage").GetString()));
        await PassAsync(rig, 1_000);
        Assert.Equal(JsonValueKind.Null, Held(rig).ValueKind);
        Assert.Equal("grey", ShowItem(rig).Light);
        Assert.DoesNotContain("HELD", State(rig).GetProperty("headline").GetString(), StringComparison.Ordinal);
    }

    /// <summary>A panic on the air is said before a hold: it is the fact, and the graver of the two.</summary>
    [Fact]
    public async Task APanicOnTheAirIsSaidFirst()
    {
        await using var rig = Two();
        await rig.Ok("PANIC ON op_1 FADE 0");
        using var ticket = await HeldAsync(rig, "BLACKOUT ON");
        Assert.Equal("all", Held(rig).GetProperty("outputs").GetString());
        Assert.Equal("red", ShowItem(rig).Light);
        Assert.StartsWith("PANIC black", State(rig).GetProperty("headline").GetString(), StringComparison.Ordinal);
    }
}
