using System.Globalization;
using System.Text;
using PlayMap.Core.Media.Packages;

namespace PlayMap.Core.Tests.Media.Packages;

/// <summary>The list a set has of itself beside the list of the package it lies in: a package that says two things is refused, whichever of the
/// two a program would have gone by.</summary>
public sealed class PackageSetListTests
{
    private static readonly PackageManifest Kept = PackageManifest.Read(PackageManifestTests.Kept).Manifest!;

    private static string List(PackageManifest m, string more = "")
    {
        var still = m.IsStill;
        static string? Frame(int? n) => n?.ToString(CultureInfo.InvariantCulture) ?? "null";
        var rate = still ? "50" : m.Rate!.Value.Denominator == 1 ? $"{m.Rate.Value.Numerator}" : $"{m.Rate.Value.Numerator}/{m.Rate.Value.Denominator}";
        var hold = still ? "\"atSeconds\": 1.5" : $"\"firstHoldFrame\": {Frame(m.FirstHoldFrame)}, \"firstOutFrame\": {Frame(m.FirstOutFrame)}";
        var files = m.Files.Where(f => f.Path.StartsWith("media/", StringComparison.Ordinal) && f.Path != PackageManifest.SetList)
            .Select(f => string.Create(CultureInfo.InvariantCulture, $"\"{f.Path[6..]}\": {f.Size}"));
        return $$"""
            { "kind": "patterns lower thirds", "version": 2, "as": "{{(still ? "still" : "sequence")}}", "rate": "{{rate}}", "frames": {{m.Frames}}, "holdMs": 80,
            {{hold}}, "sizes": ["{{string.Join("\", \"", m.Outputs.Select(o => o.Size).Distinct())}}"], "people": ["{{string.Join("\", \"", m.Outputs.Select(o => o.Person).Distinct())}}"],
            "notes": [], "made": { "people": { "p0002": { "words": "x" } } },{{more}} "files": { {{string.Join(", ", files)}} } }
            """;
    }

    private static string? At(string list, PackageManifest? m = null) => (m ?? Kept).Disagreement(Encoding.UTF8.GetBytes(list)) is { } refusal
        ? $"{refusal.Code} {refusal.At}" : null;

    [Fact]
    public void TwoListsThatSayTheSameAgree()
    {
        Assert.Null(At(List(Kept)));
        var still = Kept with
        {
            Rate = null,
            Frames = 1,
            FirstHoldFrame = null,
            FirstOutFrame = null,
        };
        Assert.Null(At(List(still), still));
        var ntsc = Kept with { Rate = new(60000, 1001), FirstHoldFrame = null, FirstOutFrame = null };
        Assert.Null(At(List(ntsc), ntsc));
    }

    [Theory]
    [InlineData("\"sequence\"", "\"still\"", "media.as")]
    [InlineData("\"rate\": \"50\"", "\"rate\": \"25\"", "media.rate")]
    [InlineData("\"rate\": \"50\"", "\"rate\": \"50/1\"", "media.rate")]
    [InlineData("\"frames\": 2", "\"frames\": 3", "media.frames")]
    [InlineData("\"firstHoldFrame\": 0", "\"firstHoldFrame\": null", "media.hold")]
    [InlineData("\"firstOutFrame\": 1", "\"firstOutFrame\": 0", "media.hold")]
    [InlineData("[\"64x36\", \"36x64\"]", "[\"36x64\", \"64x36\"]", "media.outputs")]
    [InlineData("[\"64x36\", \"36x64\"]", "[\"64x36\"]", "media.outputs")]
    [InlineData("[\"id-1042\", \"p0002\"]", "[\"id-1042\", \"p0003\"]", "media.outputs")]
    [InlineData("[\"id-1042\", \"p0002\"]", "[\"id-1042\", \"p0002\", \"p0003\"]", "media.outputs")]
    [InlineData("\"people.csv\": 61", "\"people.csv\": 62", "files")]
    [InlineData("\"people.csv\": 61", "\"people.csv\": 61, \"a.txt\": 1", "files")]
    [InlineData("\"people.csv\": 61", "\"People.csv\": 61", "files")]
    public void WhereTheySayDifferentThingsIsNamed(string from, string to, string at)
    {
        var list = List(Kept);
        Assert.Equal(2, list.Split(from).Length);
        Assert.Equal("disagrees " + at, At(list.Replace(from, to, StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("\"version\": 2", "\"version\": 1")]
    [InlineData("\"version\": 2", "\"version\": 3")]
    [InlineData("patterns lower thirds", "patterns title package")]
    [InlineData("\"frames\": 2", "\"frames\": 2.0")]
    [InlineData("\"frames\": 2", "\"frames\": 2, \"frames\": 2")]
    [InlineData("\"frames\": 2", "\"Frames\": 2")]
    [InlineData("\"firstOutFrame\": 1, ", "")]
    [InlineData("\"people.csv\": 61", "\"people.csv\": 61, \"people.csv\": 61")]
    [InlineData("\"people.csv\": 61", "\"people.csv\": 61,")]
    public void WhatIsNoListOfThisVersionIsRefused(string from, string to)
    {
        var list = List(Kept).Replace("\n", " ", StringComparison.Ordinal);
        Assert.Contains(from, list, StringComparison.Ordinal);
        Assert.Equal("disagrees media.list", At(list.Replace(from, to, StringComparison.Ordinal)));
    }

    /// <summary>Half a megabyte of empty brackets is refused by their number, before one of them is kept.</summary>
    [Fact]
    public void AListThatUnfoldsIsRefusedBeforeItIsKept()
    {
        string Brackets(int n) => $" \"x\": [{string.Join(',', Enumerable.Repeat("[]", n))}],";
        Assert.Null(At(List(Kept, Brackets(4_000))));
        var bomb = Encoding.UTF8.GetBytes(List(Kept, Brackets(170_000)));
        Assert.True(bomb.Length < PackageLimits.SetListBytes(Kept.Files.Length));
        var before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal("media.list", Kept.Disagreement(bomb)?.At);
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 100_000);

        Assert.Equal("disagrees media.list", At(List(Kept) + new string(' ', PackageLimits.SetListBytes(Kept.Files.Length))));
    }

    [Fact]
    public void AStopIsHeard()
    {
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        Assert.Throws<OperationCanceledException>(() => Kept.Disagreement(Encoding.UTF8.GetBytes(List(Kept)), stop.Token));
    }
}
