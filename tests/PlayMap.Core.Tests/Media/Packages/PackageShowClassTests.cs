using PlayMap.Core.Show;
using PlayMap.Core.Wire;

namespace PlayMap.Core.Tests.Media.Packages;

/// <summary>A package's lines in Show Mode: taking one in is heavy work a person looks at first, refused armed and never staged in a blind
/// draft; what is here is listed for anyone.</summary>
public sealed class PackageShowClassTests
{
    private static WireLine Line(string text)
    {
        Assert.True(WireGrammar.TryParse(text, out var line, out var error), error?.Reason);
        return line!;
    }

    [Theory]
    [InlineData("PACKAGE IMPORT /drive/titles", ShowClass.Heavy, VerbRisk.Review)]
    [InlineData("PACKAGE IMPORT CANCEL", ShowClass.Heavy, VerbRisk.Low)]
    [InlineData("PACKAGE LIST", ShowClass.Query, VerbRisk.Low)]
    public void EachLineHasItsClassAndRisk(string text, ShowClass expected, VerbRisk risk)
    {
        var line = Line(text);
        var spec = VerbCatalog.Match(line)!.Value.Spec;
        Assert.Equal((expected, risk), (ShowPolicy.ClassOf(spec, line), VerbCatalog.RiskOf(line)));
        Assert.False(ShowPolicy.Draftable(spec, expected));
        foreach (var role in new[] { ShowRole.Operator, ShowRole.Remote, ShowRole.Assistant, ShowRole.Approved, ShowRole.Peer })
            Assert.Equal(expected == ShowClass.Query ? ShowVerdict.Allow : ShowVerdict.Refuse,
                ShowPolicy.Decide(spec, line, role, new ShowFacts(true, false, false, false, "paired")).Verdict);
    }

    /// <summary>Another release changes what is shown: the desk may do it in an armed show, as it may give a layer another picture.</summary>
    [Theory]
    [InlineData(ShowRole.Operator, ShowVerdict.Allow, ShowVerdict.Allow)]
    [InlineData(ShowRole.Remote, ShowVerdict.Refuse, ShowVerdict.Allow)]
    [InlineData(ShowRole.Approved, ShowVerdict.Refuse, ShowVerdict.Allow)]
    [InlineData(ShowRole.Assistant, ShowVerdict.Propose, ShowVerdict.Allow)]
    public void AnotherReleaseIsTheDesksToBringWhileArmed(ShowRole role, ShowVerdict armed, ShowVerdict rehearsal)
    {
        var line = Line("PACKAGE USE pk0a0b0c01 NOW");
        var spec = VerbCatalog.Match(line)!.Value.Spec;
        Assert.Equal((ShowClass.Content, VerbRisk.High), (ShowPolicy.ClassOf(spec, line), VerbCatalog.RiskOf(line)));
        Assert.Equal((armed, rehearsal), (ShowPolicy.Decide(spec, line, role, new ShowFacts(true, false, false, false, "paired")).Verdict,
            ShowPolicy.Decide(spec, line, role, new ShowFacts(false, false, false, false, "paired")).Verdict));
    }
}
