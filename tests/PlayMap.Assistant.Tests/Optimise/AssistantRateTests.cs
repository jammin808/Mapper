using PlayMap.Core.Media;
using PlayMap.Core.Model;
using PlayMap.Core.Wire;
using PlayMap.Engine;

namespace PlayMap.Assistant.Tests.Optimise;

/// <summary>An assistant that says a sequence's rate goes through the gate everyone's line does: MEDIA RATE is Review, so it waits for a
/// person unless the settings let review lines run, and what is approved lands on the engine's own project.</summary>
public sealed class AssistantRateTests
{
    private const string Line = "MEDIA RATE md_seq 29.97";

    private static EngineCore Node() => new(EngineServices.ForTests(), Project.CreateDefault("Rate") with
    {
        Media =
        [
            new MediaItem("md_seq", "Titles", MediaKind.ImageSequence, "/nowhere", "sha256:" + new string('1', 64), 10,
                MediaInfo.Unknown with { DurationNs = SequenceRate.Default.TimeOf(120) }, []),
        ],
    });

    private static ScriptedProvider Proposing() => new ScriptedProvider()
        .Then(ScriptedProvider.Call(ScriptedProvider.Propose("c1", "the pictures were made at 29.97", Line)))
        .Then(ScriptedProvider.Say("Asked."));

    private static MediaInfo Info(EngineCore node) => node.Store.Project.FindMedia("md_seq")!.Info;

    [Fact]
    public async Task ItWaitsForAPersonAndApprovedItLands()
    {
        await using var node = Node();
        var queue = new ProposalQueue(node);
        var session = new AssistantSession(Proposing(), node, queue, AssistantSettings.Default with { Enabled = true }, new AssistantSessionOptions { SessionId = "t1" });
        await session.AskAsync("the titles are 29.97");
        var waiting = Assert.Single(queue.All);
        Assert.Equal((Line, VerbRisk.Review, ProposalState.Pending), (waiting.Line, waiting.Risk, waiting.State));
        Assert.Equal("", Info(node).FrameRate);
        Assert.Equal(ProposalState.Done, (await queue.ApproveAsync(waiting.Id, "Sam", CancellationToken.None)).State);
        Assert.Equal(("30000/1001", 4_004_000_000L), (Info(node).FrameRate, Info(node).DurationNs));
    }

    [Fact]
    public async Task ItRunsOnTheAssistantsWordOnlyWhereReviewLinesMay()
    {
        await using var node = Node();
        var queue = new ProposalQueue(node);
        var session = new AssistantSession(Proposing(), node, queue, AssistantSettings.Default with { Enabled = true, RunReviewWithoutAsking = true },
            new AssistantSessionOptions { SessionId = "t1" });
        await session.AskAsync("the titles are 29.97");
        Assert.Empty(queue.All);
        Assert.Equal("30000/1001", Info(node).FrameRate);
    }

    [Fact]
    public async Task ApprovedWhileTheShowIsArmedItIsRefusedAndNothingMoves()
    {
        await using var node = Node();
        var queue = new ProposalQueue(node);
        var session = new AssistantSession(Proposing(), node, queue, AssistantSettings.Default with { Enabled = true }, new AssistantSessionOptions { SessionId = "t1" });
        await session.AskAsync("the titles are 29.97");
        Assert.True(WireGrammar.TryParse("SHOW ARM", out var arm, out _));
        Assert.True((await node.HandleAsync(arm, SessionInfo.Desk("t"), CancellationToken.None)).Ok);
        Assert.Equal(ProposalState.Failed, (await queue.ApproveAsync(Assert.Single(queue.All).Id, "Sam", CancellationToken.None)).State);
        Assert.Equal("", Info(node).FrameRate);
    }
}
