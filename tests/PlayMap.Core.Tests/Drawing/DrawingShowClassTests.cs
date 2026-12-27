using PlayMap.Core.Show;
using PlayMap.Core.Wire;

namespace PlayMap.Core.Tests.Drawing;

/// <summary>A drawing's lines in Show Mode: reading one is heavy work, refused armed for everyone but the node; what was read is listed for
/// anyone and thrown away by nobody who is not paired.</summary>
public sealed class DrawingShowClassTests
{
    private static ShowVerdict Of(string text, ShowRole role, bool armed, bool blind = false)
    {
        Assert.True(WireGrammar.TryParse(text, out var line, out var error), error?.Reason);
        return ShowPolicy.Decide(VerbCatalog.Match(line!)!.Value.Spec, line!, role, new ShowFacts(armed, blind, false, false, "paired")).Verdict;
    }

    [Theory]
    [InlineData("DRAWING READ /stage/venue.mvr", ShowClass.Heavy, VerbRisk.Review)]
    [InlineData("DRAWING LIST LAYER 2", ShowClass.Query, VerbRisk.Low)]
    [InlineData("DRAWING ACCEPT 5c0e91ab ROWS 3 4", ShowClass.Heavy, VerbRisk.Review)]
    [InlineData("DRAWING DISCARD", ShowClass.Perform, VerbRisk.Low)]
    public void EachLineHasItsClassAndRisk(string text, ShowClass expected, VerbRisk risk)
    {
        Assert.True(WireGrammar.TryParse(text, out var line, out _));
        var spec = VerbCatalog.Match(line!)!.Value.Spec;
        Assert.Equal((expected, risk), (ShowPolicy.ClassOf(spec, line!), spec.Risk));
        Assert.False(ShowPolicy.Draftable(spec, expected));
    }

    [Fact]
    public void ReadingIsHeldFromAnArmedShowAndDiscardingIsNoStrangers()
    {
        foreach (var role in new[] { ShowRole.Operator, ShowRole.Remote, ShowRole.Assistant, ShowRole.Approved, ShowRole.Peer })
        {
            Assert.Equal(ShowVerdict.Refuse, Of("DRAWING READ /stage/venue.mvr", role, armed: true));
            Assert.Equal(ShowVerdict.Refuse, Of("DRAWING ACCEPT 5c0e91ab ALL", role, armed: true));
            Assert.Equal(ShowVerdict.Allow, Of("DRAWING LIST", role, armed: true));
        }
        Assert.Equal(ShowVerdict.Allow, Of("DRAWING DISCARD", ShowRole.Operator, armed: true));
        foreach (var armed in new[] { false, true })
        {
            Assert.NotEqual(ShowVerdict.Allow, Of("DRAWING DISCARD", ShowRole.Observer, armed));
            Assert.Equal(ShowVerdict.Allow, Of("DRAWING LIST", ShowRole.Observer, armed));
        }
    }
}
