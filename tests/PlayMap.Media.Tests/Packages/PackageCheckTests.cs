using PlayMap.Core.Media.Packages;
using PlayMap.Media.Packages;

namespace PlayMap.Media.Tests.Packages;

/// <summary>Whether a folder is the package its list says: every difference is named by its code and place, nothing of the machine and of nobody.</summary>
public sealed class PackageCheckTests : IDisposable
{
    private readonly PackageBench _bench = new();

    public void Dispose() => _bench.Dispose();

    private static string[] Found(PackageChecked check) => [.. check.Findings.Select(f => $"{f.Code} {f.Path}")];

    private string[] Whole() => Found(PackageCheck.Whole(_bench.Source));

    [Fact]
    public void ThePackageAsItWasMadeIsWhole()
    {
        var sizes = _bench.Manifest.Files.Sum(f => f.Size);
        var told = new List<PackageProgress>();
        var whole = PackageCheck.Whole(_bench.Source, told.Add);
        Assert.Equal((PackageState.Valid, PackageStanding.None, 0, _bench.Manifest.Hash), (whole.State, whole.Standing, whole.Found, whole.Manifest!.Hash));
        Assert.Equal(new PackageProgress(sizes, sizes), told[^1]);
        Assert.Equal(told.OrderBy(p => p.Done), told);
        Assert.Equal(PackageState.Complete, PackageCheck.Quick(_bench.Source).State);

        // What a system leaves in a folder by itself is no difference, nor is an approval.
        File.WriteAllText(_bench.At("media/Thumbs.db"), "x");
        File.WriteAllText(_bench.At("._sheet"), "x");
        PackageBench.Approve(_bench.Source, _bench.Manifest.Hash);
        whole = PackageCheck.Whole(_bench.Source + Path.DirectorySeparatorChar);
        Assert.Equal((PackageState.Valid, PackageStanding.Approved), (whole.State, whole.Standing));
        Assert.Equal(PackageStanding.Unproved, PackageCheck.Quick(_bench.Source).Standing);
        Assert.DoesNotContain("Fenn", whole.ToString(), StringComparison.Ordinal);
    }

    /// <summary>One byte is another, in a file whose size and time are the ones it had: only reading it tells.</summary>
    [Fact]
    public void AFlippedByteIsNamed()
    {
        Assert.Equal(PackageState.Valid, PackageCheck.Whole(_bench.Source).State);
        PackageBench.Flip(_bench.At(_bench.First));
        Assert.Equal(PackageState.Complete, PackageCheck.Quick(_bench.Source).State);
        PackageBench.Approve(_bench.Source, _bench.Manifest.Hash);
        var check = PackageCheck.Whole(_bench.Source);
        Assert.Equal((PackageState.Differs, PackageStanding.Unproved, 1), (check.State, check.Standing, check.Found));
        Assert.Equal([$"hash {_bench.First}"], Found(check));
        Assert.Contains(_bench.First, check.Words, StringComparison.Ordinal);
    }

    [Fact]
    public void AFileThatIsMissingExtraOrShorterIsNamed()
    {
        File.Delete(_bench.At("read-me.txt"));
        File.WriteAllText(_bench.At("media/Mara Fenn.txt"), "x");
        Directory.CreateDirectory(_bench.At("more"));
        File.WriteAllText(_bench.At("more/inside.txt"), "x");
        using (var file = File.OpenWrite(_bench.At("sheet/sheet-001.png")))
            file.SetLength(file.Length - 1);
        string[] expected = ["extra media/Mara Fenn.txt", "extra more", "missing read-me.txt", "size sheet/sheet-001.png"];
        Assert.Equal(expected, Whole());
        var quick = PackageCheck.Quick(_bench.Source);
        Assert.Equal(expected, Found(quick));
        // A name that is not listed may be a person's: no words have it.
        Assert.Equal("something is in it that is not listed, and 3 more", quick.Words);
    }

    [Fact]
    public void ManyDifferencesAreCountedAndTheFirstNamed()
    {
        Directory.Delete(_bench.At("media/p0001"), recursive: true);
        var check = PackageCheck.Quick(_bench.Source);
        Assert.Equal((28, PackageCheck.Named), (check.Found, check.Findings.Length));
    }

    /// <summary>A folder of a million other things is not gone through, whoever was chosen by mistake.</summary>
    [Fact]
    public void AFolderOfManyOtherThingsIsNotLookedThrough()
    {
        var given = 0;
        var disk = new CrowdedDisk(() => given++);
        Assert.Equal(PackageState.Differs, PackageBench.Whole(_bench.Source, disk).State);
        Assert.InRange(given, 1_000, 1_200);
    }

    private sealed class CrowdedDisk(Action give) : PackageDisk
    {
        public override IEnumerable<PackageEntry> In(string folder, string inside)
        {
            for (var n = 0; n < 1_000_000; n++)
            {
                give();
                yield return new PackageEntry($"{inside}x{n}", false, false, 1, DateTime.UnixEpoch);
            }
        }
    }

    [Fact]
    public void ALinkIsNamedAndNotFollowed()
    {
        var elsewhere = _bench.Copy("elsewhere", PackageIdentityTests.Sequence);
        try
        {
            File.Delete(_bench.At(_bench.First));
            File.CreateSymbolicLink(_bench.At(_bench.First), Path.Combine(elsewhere, _bench.First));
            Directory.Delete(_bench.At("sheet"), recursive: true);
            Directory.CreateSymbolicLink(_bench.At("sheet"), Path.Combine(elsewhere, "sheet"));
            Directory.CreateSymbolicLink(_bench.Beside("link"), elsewhere);
        }
        catch (Exception ex) when (OperatingSystem.IsWindows() && ex is IOException or UnauthorizedAccessException)
        {
            // Windows gives a link's making to an administrator or to developer mode; where it is not given there is no link to follow.
            return;
        }
        var opened = new List<string>();
        var disk = new AskedDisk((what, path) => opened.Add($"{what} {path}"));
        Assert.Equal([$"link {_bench.First}", "link sheet", "missing sheet/sheet-001.png"], Found(PackageBench.Whole(_bench.Source, disk)));
        Assert.DoesNotContain(opened, o => o.StartsWith("in ", StringComparison.Ordinal) && o.EndsWith("sheet", StringComparison.Ordinal));
        var folder = PackageCheck.Whole(_bench.Beside("link"));
        Assert.Equal((PackageState.Differs, "the folder is a link, which is not followed"), (folder.State, folder.Words));
    }

    [Fact]
    public void APackageThatIsStillWrittenIsNotWholeYet()
    {
        File.WriteAllText(_bench.At(PackageManifest.UnfinishedName), "");
        Assert.Equal(PackageState.Unfinished, PackageCheck.Whole(_bench.Source).State);
        File.Delete(_bench.At(PackageManifest.UnfinishedName));
        File.Delete(_bench.At(PackageManifest.FileName));
        var none = PackageCheck.Whole(_bench.Source);
        Assert.Equal((PackageState.Unfinished, PackageRefusal.NoManifest), (none.State, none.Refusal!.Code));
        Assert.Equal(PackageState.Unread, PackageCheck.Whole(_bench.Beside("nowhere")).State);
        Assert.Equal(PackageState.Unread, PackageCheck.Whole("a\0b").State);
    }

    /// <summary>A list says of a file what it likes: no more of it is asked for than that, whatever lies there.</summary>
    [Fact]
    public void NoByteIsReadPastTheSizeListed()
    {
        var listed = _bench.Manifest.Files.First(f => f.Path == "read-me.txt");
        var bytes = File.ReadAllBytes(_bench.At("read-me.txt"));
        string[] At(ChangingFile file) => Found(PackageBench.Whole(_bench.Source, new SwappedDisk("read-me.txt", file)));

        using var lies = new ChangingFile([.. bytes, .. new byte[5000]], listed.Size, listed.Size);
        Assert.Empty(At(lies));
        Assert.Equal(listed.Size, lies.Asked);

        using var longer = new ChangingFile([.. bytes, 1]);
        Assert.Equal(["moved read-me.txt"], At(longer));
        Assert.Equal(0, longer.Asked);
        using var grows = new ChangingFile(bytes, listed.Size, listed.Size + 1);
        Assert.Equal(["moved read-me.txt"], At(grows));
        using var shrinks = new ChangingFile(bytes[..^1], listed.Size, listed.Size);
        Assert.Equal(["moved read-me.txt"], At(shrinks));
    }

    private sealed class SwappedDisk(string name, Stream file) : PackageDisk
    {
        public override Stream Open(string path) => path.EndsWith(name, StringComparison.Ordinal) ? file : base.Open(path);
    }

    /// <summary>What comes, goes or changes behind the reading is seen by the look after it.</summary>
    [Fact]
    public void WhatChangesWhileThePackageIsReadIsNamed()
    {
        var last = _bench.Manifest.Files[^1].Path;
        var done = false;
        var check = PackageCheck.Whole(_bench.Source, told =>
        {
            if (done || told.Done < told.Of)
                return;
            done = true;
            File.SetLastWriteTimeUtc(_bench.At(_bench.First), new DateTime(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            File.WriteAllText(_bench.At("late.txt"), "x");
            File.Delete(_bench.At("read-me.txt"));
        });
        Assert.NotEqual("read-me.txt", last);
        Assert.Equal(["extra late.txt", $"moved {_bench.First}", "missing read-me.txt"], Found(check));
    }

    /// <summary>The approval is read after every file, and nobody is told anything after the last look, who could hold it there.</summary>
    [Fact]
    public void TheApprovalIsReadLast()
    {
        PackageBench.Approve(_bench.Source, _bench.Manifest.Hash);
        var asks = new List<string>();
        var disk = new AskedDisk((what, path) => asks.Add($"{what} {Path.GetFileName(path)}"));
        Assert.Equal(PackageStanding.Approved, PackageBench.Whole(_bench.Source, disk, _ => asks.Add("told")).Standing);
        Assert.Equal([$"at {PackageManifest.ApprovalName}", $"open {PackageManifest.ApprovalName}"], asks[^2..]);
        Assert.True(asks.LastIndexOf("told") < asks.LastIndexOf("in source"));

        foreach (var (text, standing) in new[] { ("{}", PackageStanding.Unreadable), (new string(' ', 5000), PackageStanding.Unreadable) })
        {
            File.WriteAllText(_bench.At(PackageManifest.ApprovalName), text);
            var check = PackageCheck.Whole(_bench.Source);
            Assert.Equal((PackageState.Valid, standing), (check.State, check.Standing));
        }
        PackageBench.Approve(_bench.Source, PackageManifest.HashOf([]));
        Assert.Equal(PackageStanding.ForAnother, PackageCheck.Whole(_bench.Source).Standing);
    }

    [Fact]
    public void AStopIsHeardBetweenFilesAndFromWhoeverIsTold()
    {
        for (var at = 1; at <= 100; at += 33)
        {
            using var stop = new CancellationTokenSource();
            var told = 0;
            Assert.Throws<OperationCanceledException>(() => PackageCheck.Whole(_bench.Source, _ =>
            {
                if (++told == at)
                    stop.Cancel();
            }, stop.Token));
            Assert.Equal(at, told);
        }
    }

    [Fact]
    public void APictureOfAnotherSizeIsRefused()
    {
        _bench.List(_bench.First, png => png[19]++);
        Assert.Equal([$"picture {_bench.First}"], Whole());
    }

    [Fact]
    public void APackageThatSaysTwoThingsIsRefused()
    {
        _bench.List(PackageManifest.SetList, list => list.AsSpan().Replace((byte)'8', (byte)'9'));
        var check = PackageCheck.Whole(_bench.Source);
        Assert.Equal((PackageState.Refused, PackageRefusal.Disagrees), (check.State, check.Refusal?.Code));
    }

    [Fact]
    public void AListThatIsRefusedOpensNothingElse()
    {
        _bench.Say("\"release\": 3", "\"release\": 0");
        var disk = new AskedDisk((what, path) => Assert.False(what is "in" || (what == "open" && !path.EndsWith(PackageManifest.FileName, StringComparison.Ordinal))));
        var check = PackageBench.Whole(_bench.Source, disk);
        Assert.Equal((PackageState.Refused, "release"), (check.State, check.Refusal!.At));
        // One longer than any list is refused by its length.
        using (var file = File.OpenWrite(_bench.At(PackageManifest.FileName)))
            file.SetLength(PackageLimits.ManifestBytes + 1L);
        disk = new AskedDisk((what, _) => Assert.NotEqual("open", what));
        Assert.Equal(PackageRefusal.TooLong, PackageBench.Whole(_bench.Source, disk).Refusal!.Code);
    }

    [Fact]
    public void ADiskThatDoesNotAnswerSaysNothingOfThePackage()
    {
        var disk = new AskedDisk((what, path) =>
        {
            if (what == "open" && path.EndsWith(".png", StringComparison.Ordinal))
                throw new IOException("the disk");
        });
        var check = PackageBench.Whole(_bench.Source, disk);
        Assert.Equal((PackageState.Unread, 0), (check.State, check.Found));
    }

    public static TheoryData<bool, string, byte[]> Pictures()
    {
        (string, byte[]) pixels = ("IDAT", [1, 2, 3]), end = ("IEND", []);
        var whole = PackageBench.Png(64, 36, ("sBIT", [8, 8, 8, 8]), pixels, pixels, end);
        return new()
        {
            { true, "as Patterns writes it", whole },
            { false, "another width", PackageBench.Png(65, 36, pixels, end) },
            { false, "another height", PackageBench.Png(64, 37, pixels, end) },
            { false, "a huge one", PackageBench.Png(int.MaxValue, 36, pixels, end) },
            { false, "words in it", PackageBench.Png(64, 36, pixels, ("zTXt", [1]), end) },
            { false, "an animation", PackageBench.Png(64, 36, ("acTL", new byte[8]), pixels, end) },
            { false, "words in its end", PackageBench.Png(64, 36, pixels, ("IEND", [1])) },
            { false, "more behind it", [.. whole, 0] },
            { false, "cut off in its end", whole[..^1] },
            { false, "cut off before its end", PackageBench.Png(64, 36, pixels) },
            { false, "no picture", new byte[200] },
            { false, "empty", [] },
        };
    }

    [Theory]
    [MemberData(nameof(Pictures))]
    public void APictureHoldsItsPixelsAlone(bool good, string what, byte[] png)
    {
        foreach (var piece in new[] { 1, 7, 4096 })
        {
            var walk = new PngWalk(64, 36);
            foreach (var part in png.Chunk(piece))
                walk.Take(part);
            Assert.True(good == walk.IsWhole, $"{what}, {piece} bytes at a time");
        }
    }
}
