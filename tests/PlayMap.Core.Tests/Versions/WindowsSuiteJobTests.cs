using System.Text.RegularExpressions;
using PlayMap.Core.Tests.Model;

namespace PlayMap.Core.Tests.Versions;

/// <summary>Which Windows job runs which test project: tools/ci-tests.ps1 says it, the workflow's jobs ask it for their own.</summary>
public sealed partial class WindowsSuiteJobTests
{
    /// <summary>The script gives every test project to one job, so each of its jobs asks for its suites once and no job asks for
    /// another's: a job that went, or asked by a wrong name, would leave suites unrun on Windows with every check green.</summary>
    [Fact]
    public void EveryJobTheScriptGivesSuitesToAsksForItsOwnOnce()
    {
        var root = RoundTwoSample.RepoRoot();
        var script = File.ReadAllText(Path.Combine(root, "tools", "ci-tests.ps1"));
        var elsewhere = Elsewhere().Match(script);
        var table = Table().Match(script);
        Assert.True(elsewhere.Success && table.Success, "tools/ci-tests.ps1 says no $SuitesElsewhere or no $SuiteJobs");
        var rows = Row().Matches(table.Groups[1].Value);
        Assert.NotEmpty(rows);
        // Each line of the table is a row read here or a comment: one written another way would move a suite unseen.
        Assert.Equal(table.Groups[1].Value.Split('\n').Select(l => l.Trim()).Count(l => l.Length > 0 && !l.StartsWith('#')), rows.Count);
        var given = rows.Select(r => r.Groups[2].Value).Append(elsewhere.Groups[1].Value).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);

        var asked = new List<(string Job, string Of)>();
        var job = "";
        foreach (var line in File.ReadAllLines(Path.Combine(root, ".github", "workflows", "build.yml")))
        {
            if (JobKey().Match(line) is { Success: true } key)
                job = key.Groups[1].Value;
            if (!line.TrimStart().StartsWith('#') && line.Contains("ci-tests.ps1 -Suites", StringComparison.Ordinal))
                asked.Add((job, Asks().Match(line).Groups[1].Value));
        }
        Assert.All(asked, a => Assert.Equal(a.Job, a.Of));
        Assert.Equal(given, asked.Select(a => a.Job).Order(StringComparer.Ordinal));

        // A project the table names is one of the tree's.
        Assert.All(rows, r => Assert.True(File.Exists(Path.Combine(root, "tests", r.Groups[1].Value, r.Groups[1].Value + ".csproj")), r.Value));
    }

    [GeneratedRegex(@"^\$SuitesElsewhere = '([^']+)'", RegexOptions.Multiline)]
    private static partial Regex Elsewhere();

    [GeneratedRegex(@"^\$SuiteJobs = @\{(.*?)^\}", RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex Table();

    [GeneratedRegex(@"^\s*'([^']+)'\s*=\s*'([^']+)'\s*$", RegexOptions.Multiline)]
    private static partial Regex Row();

    [GeneratedRegex("^  ([a-z0-9-]+):$")]
    private static partial Regex JobKey();

    [GeneratedRegex(@"run: \./tools/ci-tests\.ps1 -Suites -Of ([a-z0-9-]+)$")]
    private static partial Regex Asks();
}
