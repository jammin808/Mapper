using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using PlayMap.Core.Media.Packages;
using PlayMap.Core.Time;

namespace PlayMap.Core.Tests.Media.Packages;

/// <summary>PlayMap's own reader of a delivery package beside Patterns' cases, which both programs' tests go through: each case is taken or
/// refused by the same code at the same place in both.</summary>
public sealed class PackageManifestTests
{
    private static byte[] Shared(string name, [CallerFilePath] string here = "") => File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(here)!, name));

    internal static readonly byte[] Kept = Shared("PackageManifest.json");

    private static readonly JsonElement Cases = JsonDocument.Parse(Shared("PackageCases.json")).RootElement.Clone();

    internal static string Text => Encoding.UTF8.GetString(Kept);

    /// <summary>The kept list with one text, there exactly once, for another.</summary>
    internal static byte[] With(string from, string to)
    {
        Assert.Equal(2, Text.Split(from).Length);
        return Encoding.UTF8.GetBytes(Text.Replace(from, to, StringComparison.Ordinal));
    }

    private static (string?, string?) At(PackageRefusal? refusal) => (refusal?.Code, refusal?.At);

    [Fact]
    public void TheSharedFilesArePatternsOwn()
    {
        Assert.Equal("sha256:870333edd752ff7fc3c875b0216ad431c78139f811e62f2960339d0e8e04e1a5", PackageManifest.HashOf(Shared("PackageCases.json")));
        Assert.Equal("sha256:a2bff3a858f7e88c7a76887790fc32634deaf05932a22eab945a05c557d3bc06", PackageManifest.HashOf(Kept));
        Assert.Equal(Text, Cases.GetProperty("manifest").GetString());
    }

    [Fact]
    public void TheKeptListIsReadAsItSays()
    {
        var read = PackageManifest.Read(Kept);
        Assert.Null(read.Refusal);
        Assert.Empty(read.Unknown);
        var m = read.Manifest!;
        Assert.Equal((PackageManifest.HashOf(Kept), "clean", 3), (m.Hash, m.Name, m.Release));
        Assert.Equal("a2bf f3a8 58f7", PackageManifest.Short(m.Hash));
        Assert.Equal((new FrameRate(50, 1), 2, 0, 1), (m.Rate!.Value, m.Frames, m.FirstHoldFrame!.Value, m.FirstOutFrame!.Value));
        Assert.False(m.IsStill);
        PackageOutput[] outputs = [new("id-1042", 64, 36), new("id-1042", 36, 64), new("p0002", 64, 36), new("p0002", 36, 64)];
        Assert.Equal(outputs, m.Outputs.ToArray());
        Assert.Equal(14, m.Files.Length);
        Assert.Equal(new PackageFile("read-me.txt", 812, "sha256:" + new string('c', 64)), m.Files[12]);
        Assert.Equal("media/p0002/36x64/p0002_36x64_00001.png", m.PictureOf(m.Outputs[3], 1));

        // The identity is of the bytes as they lie there: one space more is another package that says the same.
        var spaced = PackageManifest.Read([.. Kept, (byte)' ']).Manifest!;
        Assert.Equal(outputs, spaced.Outputs.ToArray());
        Assert.NotEqual(m.Hash, spaced.Hash);
    }

    [Fact]
    public void EveryPathOfTheTable()
    {
        foreach (var row in Cases.GetProperty("paths").EnumerateArray())
        {
            var path = row.GetProperty("path").GetString()!;
            var trouble = PackagePath.Trouble(path);
            Assert.True(trouble is null == row.GetProperty("ok").GetBoolean(), $"{row}: {trouble}");
        }
        foreach (var row in Cases.GetProperty("lists").EnumerateArray())
        {
            string[] paths = [.. row.GetProperty("paths").EnumerateArray().Select(p => p.GetString()!)];
            Assert.Equal((row.ToString(), row.GetProperty("code").GetString(), row.GetProperty("at").GetString()),
                (row.ToString(), At(PackagePath.Trouble(paths, "files[].path")).Item1, At(PackagePath.Trouble(paths, "files[].path")).Item2));
        }
    }

    [Fact]
    public void EveryListOfTheTable()
    {
        var wrong = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in Cases.GetProperty("cases").EnumerateArray())
        {
            var text = Text;
            if (row.TryGetProperty("change", out var changes))
            {
                foreach (var change in changes.EnumerateArray())
                {
                    Assert.Equal(2, text.Split(change[0].GetString()!).Length);
                    text = text.Replace(change[0].GetString()!, change[1].GetString()!, StringComparison.Ordinal);
                }
            }
            byte[] Around(string name) => row.TryGetProperty(name, out var hex) ? Convert.FromHexString(hex.GetString()!) : [];
            var read = PackageManifest.Read([.. Around("before"), .. Encoding.UTF8.GetBytes(text), .. Around("after")]);

            var (code, at) = (row.GetProperty("code").GetString(), row.GetProperty("at").GetString());
            if ((code, at) != At(read.Refusal) || (read.Manifest is null) != (code is not null))
                wrong.Add($"{row.GetProperty("why")}: {code} at '{at}', and it was {read.Refusal}");
            string[] unknown = row.TryGetProperty("unknown", out var names) ? [.. names.EnumerateArray().Select(n => n.GetString()!)] : [];
            if (code is null && !unknown.SequenceEqual(read.Unknown))
                wrong.Add($"{row.GetProperty("why")}: unknown {string.Join(", ", read.Unknown)}");
            seen.Add(code ?? "");
        }
        Assert.Empty(wrong);
        // These three are of a file's length, and of no file, and have tests of their own.
        var codes = typeof(PackageRefusal).GetFields(BindingFlags.Public | BindingFlags.Static).Select(f => (string)f.GetRawConstantValue()!);
        Assert.Equal([PackageRefusal.NoManifest, PackageRefusal.TooLong, PackageRefusal.TooMany], codes.Where(c => !seen.Contains(c)));
    }

    /// <summary>What goes to a page or a journal repeats nothing of a stranger's file but an unknown field's name, and that without a mark
    /// that turns a line round or ends one.</summary>
    [Fact]
    public void WhatAStrangersFileSaysIsNotRepeated()
    {
        var many = string.Concat(Enumerable.Range(0, 30).Select(n => string.Create(CultureInfo.InvariantCulture, $", \"u{n}\": {n}")));
        var read = PackageManifest.Read(With("\"release\": 3", $"\"release\": 3, {JsonSerializer.Serialize("x\u202e\n" + new string('y', 5000))}: 1{many}"));
        Assert.NotNull(read.Manifest);
        Assert.Equal(20, read.Unknown.Length);
        Assert.StartsWith("x\uFFFD\uFFFDyyy", read.Unknown[0], StringComparison.Ordinal);
        Assert.True(read.Unknown[0].Length <= 80);

        var refused = PackageManifest.Read(With("read-me.txt", "Quillfeather secret.txt")).Refusal!;
        Assert.Equal((PackageRefusal.Path, "files[12].path"), At(refused));
        Assert.DoesNotContain("Quillfeather", refused.Words, StringComparison.Ordinal);
        Assert.Contains("version 7", PackageManifest.Read(With("\"version\": 1", "\"version\": 7")).Refusal!.Words, StringComparison.Ordinal);
    }

    /// <summary>The kept list with this many files, the added paths <paramref name="length"/> long, and spaces up to so many bytes.</summary>
    private static byte[] Long(int files, int length, int bytes)
    {
        const string list = "\"files\": [";
        var at = Text.IndexOf(list, StringComparison.Ordinal) + list.Length;
        var made = new byte[Math.Max(bytes, Kept.Length + files * (length + 120))];
        made.AsSpan().Fill((byte)' ');
        var used = Encoding.ASCII.GetBytes(Text.AsSpan(0, at), made);
        var pad = string.Join('/', Enumerable.Repeat(new string('z', 48), 4))[..(length - 8)];
        var hash = "sha256:" + new string('a', 64);
        for (var n = 14; n < files; n++)
            used += Encoding.ASCII.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{{\"path\":\"{pad}{n:D8}\",\"size\":{n},\"hash\":\"{hash}\"}},"), made.AsSpan(used));
        Encoding.ASCII.GetBytes(Text.AsSpan(at), made.AsSpan(used));
        return made;
    }

    /// <summary>The longest list there may be costs what it lists; one byte or one file more is refused.</summary>
    [Fact]
    public void TheLongestListIsReadInsideABound()
    {
        var bytes = Long(250_000, 200, 134_217_728);
        Assert.Equal(134_217_728, bytes.Length);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var read = PackageManifest.Read(bytes);
        var cost = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Null(read.Refusal);
        Assert.Equal(250_000, read.Manifest!.Files.Length);
        Assert.InRange(cost, 100_000_000, 500_000_000);

        Assert.Equal((PackageRefusal.TooLong, ""), At(PackageManifest.Read([.. bytes, (byte)' ']).Refusal));
        Assert.Equal((PackageRefusal.TooMany, "files"), At(PackageManifest.Read(Long(250_001, 8, 0)).Refusal));
    }

    /// <summary>Each is a whole number to one reader of JSON and not to another.</summary>
    [Theory]
    [InlineData("-0")]
    [InlineData("0.0")]
    [InlineData("0e3")]
    public void ANumberIsItsDigitsAlone(string number) =>
        Assert.Equal((PackageRefusal.Value, "media.hold.first"), At(PackageManifest.Read(With("\"first\": 0", $"\"first\": {number}")).Refusal));

    [Fact]
    public void AnObjectWithTooManyFieldsIsRefused()
    {
        var fields = string.Concat(Enumerable.Range(0, 10_001).Select(n => string.Create(CultureInfo.InvariantCulture, $"\"u{n}\": 0, ")));
        Assert.Equal(PackageRefusal.TooMany, PackageManifest.Read(With("\"release\": 3", fields + "\"release\": 3")).Refusal?.Code);
    }

    [Fact]
    public void AStopIsHeardWhileAListIsRead()
    {
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        Assert.Throws<OperationCanceledException>(() => PackageManifest.Read(Kept, stop.Token));
    }

    private const string For = "sha256:3b066804f6d1d077173cfe4d06002e6a61e6f21c2b2e648417962115f1afcd8e";

    private static string Approval(string by = "\"Name as typed\"", string at = "2026-12-24T15:06:55Z", string more = "") =>
        $"{{ \"kind\": \"patterns package approval\", \"version\": 1, \"package\": \"{For}\", \"by\": {by}, \"at\": \"{at}\"{more} }}";

    [Fact]
    public void AnApprovalIsOfOnePackageAndItsGiverIsNotKept()
    {
        var approval = PackageApproval.Read(Encoding.UTF8.GetBytes(Approval()))!;
        Assert.Equal((For, new DateTime(2026, 12, 24, 15, 6, 55, DateTimeKind.Utc), DateTimeKind.Utc), (approval.Package, approval.At, approval.At.Kind));
        Assert.DoesNotContain("typed", approval.ToString(), StringComparison.Ordinal);
        Assert.NotNull(PackageApproval.Read(Encoding.UTF8.GetBytes(Approval(more: ", \"room\": \"x\""))));

        PackageStanding Of(string text, string package) => PackageApproval.Of(Encoding.UTF8.GetBytes(text), package);
        Assert.Equal(PackageStanding.Unproved, Of(Approval(), For));
        Assert.Equal(PackageStanding.ForAnother, Of(Approval(), PackageManifest.HashOf(Kept)));
        Assert.Equal(PackageStanding.Unreadable, Of("", For));
    }

    [Theory]
    [InlineData("\"\"")]
    [InlineData("7")]
    [InlineData("\"a\\u202eb\"")]
    [InlineData("\"\\ud83d\"")]
    [InlineData("\"a\", \"by\": \"b\"")]
    public void AnApprovalByNobodyIsNone(string by) => Assert.Null(PackageApproval.Read(Encoding.UTF8.GetBytes(Approval(by))));

    [Fact]
    public void AnApprovalThatIsNotAsWrittenIsNone()
    {
        Assert.NotNull(PackageApproval.Read(Encoding.UTF8.GetBytes(Approval($"\"{new string('a', 80)}\""))));
        string[] wrong =
        [
            Approval($"\"{new string('a', 81)}\""), Approval(at: "2026-12-24T15:06:55.0Z"), Approval(at: "2026-12-24 15:06:55"), Approval(at: "2026-13-24T15:06:55Z"),
            Approval().Replace("\"version\": 1", "\"version\": 2", StringComparison.Ordinal), Approval().Replace("package approval", "title package", StringComparison.Ordinal),
            Approval().Replace(For, For.ToUpperInvariant(), StringComparison.Ordinal), Approval(more: ","), Approval() + new string(' ', 4096), "\uFEFF" + Approval(), "null",
        ];
        Assert.All(wrong, w => Assert.Null(PackageApproval.Read(Encoding.UTF8.GetBytes(w))));
    }
}
