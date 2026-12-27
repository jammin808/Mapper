using System.Text.Json;
using PlayMap.Core.Model;
using PlayMap.Core.Wire;
using PlayMap.Engine.Tests.Facade;

namespace PlayMap.Engine.Tests.Spine;

/// <summary>Half of a UTF-16 pair in a project's text, on each road that reads one: refused in words, with nothing changed.</summary>
public sealed class HalfPairRoadTests
{
    private const string Why = "half of a UTF-16 pair";

    private static string Broken() => ProjectJson.Serialize(Project.CreateDefault("Show")).Replace("\"Show\"", "\"\\ud800\"", StringComparison.Ordinal);

    [Fact]
    public async Task OpeningSettingAndAddingAreRefusedInWords()
    {
        await using var rig = new SiteRig();
        var project = rig.Engine.Store.Project;
        await File.WriteAllTextAsync(rig.File("half.playmap"), Broken());
        Assert.StartsWith("could not open half.playmap: ", await rig.Refused("PROJECT OPEN " + WireGrammar.Quote(rig.File("half.playmap"))), StringComparison.Ordinal);
        Assert.Contains(Why, await rig.Refused("PROJECT OPEN " + WireGrammar.Quote(rig.File("half.playmap"))), StringComparison.Ordinal);
        Assert.Contains(Why, await rig.Refused("SET cv_main name \"\\ud800\""), StringComparison.Ordinal);
        Assert.Contains(Why, await rig.Refused("ADD canvas {\"name\":\"\\ud800\"}"), StringComparison.Ordinal);
        Assert.Contains(Why, await rig.Refused("ADD canvas {\"na\\ud800me\":\"x\"}"), StringComparison.Ordinal);
        await rig.Ok("BLIND ON");
        Assert.Contains(Why, await rig.Refused("SET cv_main name \"\\ud800\""), StringComparison.Ordinal);
        Assert.Same(project, rig.Engine.Store.Project);
        Assert.Same(project, rig.Engine.Snapshot.Draft!.Project);
    }

    [Fact]
    public async Task ARecoveryIsRefusedAsAMalformedText()
    {
        await using var rig = new SiteRig();
        var project = rig.Engine.Store.Project;
        await File.WriteAllTextAsync(rig.File("half.playmap"), Broken());
        var record = await rig.Engine.Lane.RunAsync(() => RecoveryRecord.Capture(rig.Engine));
        foreach (var broken in new[] { record with { UnsavedProjectJson = Broken() }, record with { UnsavedProjectJson = null, ProjectPath = rig.File("half.playmap") } })
            Assert.Contains(Why, (await Assert.ThrowsAnyAsync<JsonException>(() => rig.Engine.RestoreAsync(broken))).Message, StringComparison.Ordinal);
        Assert.Same(project, rig.Engine.Store.Project);
    }
}
