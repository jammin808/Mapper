using System.Collections.Immutable;
using PlayMap.Core.Media.Packages;
using PlayMap.Media.Packages;

namespace PlayMap.Media.Tests.Packages;

/// <summary>A package comes in whole, checked from this node's own disk, or leaves nothing; and what is here is found by its identity.</summary>
public sealed class PackageStoreTests : IDisposable
{
    private readonly PackageBench _bench = new();

    public void Dispose() => _bench.Dispose();

    private string Name => $"Titles-r3-{PackageManifest.Digits(_bench.Manifest.Hash)}";

    private PackageImported Import(PackageDisk? disk = null, Action<PackageProgress>? progress = null, CancellationToken stop = default) =>
        new PackageStore(_bench.Home, disk ?? PackageDisk.Real).Import(_bench.Source, progress, stop);

    /// <summary>Refused with these words and nothing left, not even the folder of an import.</summary>
    private void Refused(string words, PackageImported import, params string[] here)
    {
        Assert.Null(import.Package);
        Assert.Contains(words, import.Words, StringComparison.Ordinal);
        Assert.DoesNotContain(_bench.Beside(""), import.Words, StringComparison.Ordinal);
        Assert.Equal(here, _bench.Here());
    }

    [Fact]
    public void APackageTakenBackLeavesNothingAndIsNotFound()
    {
        var store = new PackageStore(_bench.Home, PackageDisk.Real);
        var package = store.Import(_bench.Source).Package!;
        store.TakeBack(package);
        Assert.Empty(_bench.Here());
        Assert.Empty(store.Packages);
        Assert.All(package.Manifest.Identities(), i => Assert.False(store.TryFind(i, out _)));
        Assert.NotNull(store.Import(_bench.Source).Package);
    }

    [Fact]
    public async Task APackageComesInWholeAndIsFoundByItsIdentity()
    {
        PackageBench.Approve(_bench.Source, _bench.Manifest.Hash);
        File.WriteAllText(_bench.At("media/Thumbs.db"), "x");
        var asks = 0;
        var store = new PackageStore(_bench.Home, new AskedDisk((_, _) => asks++));
        var told = new List<PackageProgress>();
        var import = store.Import(_bench.Source, told.Add);
        Assert.Equal((true, false, ""), (import.New, import.ApprovalNew, import.Words));
        var package = import.Package!;
        Assert.Equal((Path.Combine(_bench.Packages, Name), PackageStanding.Approved), (package.Folder, package.Standing));
        Assert.Equal([Name], _bench.Here());
        Assert.Equal([package], store.Packages.ToArray());
        Assert.Equal(told.OrderBy(p => p.Done), told);
        Assert.Equal(told[^1].Of, told[^1].Done);

        // Exactly what is listed was copied, with the list and the approval.
        string[] files = [.. Directory.EnumerateFiles(package.Folder, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(package.Folder, f).Replace(Path.DirectorySeparatorChar, '/')).Order(StringComparer.Ordinal)];
        Assert.Equal(package.Manifest.Files.Select(f => f.Path).Append(PackageManifest.FileName).Append(PackageManifest.ApprovalName).Order(StringComparer.Ordinal), files);
        Assert.All(files, f => Assert.Equal(File.ReadAllBytes(_bench.At(f)), File.ReadAllBytes(Path.Combine(package.Folder, f))));

        // The next start finds the same, and looking a picture up asks no disk.
        var next = new PackageStore(_bench.Home, new AskedDisk((_, _) => asks++));
        next.Load();
        asks = 0;
        foreach (var here in new[] { store, next })
        {
            foreach (var (identity, output) in package.Manifest.Identities().Zip(package.Manifest.Outputs))
            {
                Assert.True(here.TryFind(identity, out var location));
                Assert.Equal(identity, (await new ContentHasher().HashSequenceAsync(location, ImageSequence.Resolve(location))).Hash);
                Assert.EndsWith(Path.Combine(output.Person, output.Size), location, StringComparison.Ordinal);
            }
            Assert.False(here.TryFind(package.Manifest.Hash, out _));
        }
        Assert.Equal(PackageStanding.Unproved, Assert.Single(next.Packages).Standing);
        Assert.Equal(0, asks);
    }

    [Theory]
    [InlineData("../..", "package")]
    [InlineData("C:\\\\x", "Cx")]
    [InlineData("Lower Thirds 2026_ü", "LowerThirds2026")]
    [InlineData("0123456789012345678901234567890123456789extra", "0123456789012345678901234567890123456789")]
    public void ANameStaysInTheFolder(string name, string folder)
    {
        _bench.Say("\"name\": \"Titles\"", $"\"name\": \"{name}\"");
        var package = Import().Package!;
        Assert.Equal([$"{folder}-r3-{PackageManifest.Digits(package.Manifest.Hash)}"], _bench.Here());
        var next = new PackageStore(_bench.Home);
        next.Load();
        Assert.Equal(package.Folder, Assert.Single(next.Packages).Folder);
    }

    [Fact]
    public void TwoPackagesOfOneNameAndReleaseAreTwo()
    {
        var store = new PackageStore(_bench.Home);
        var first = store.Import(_bench.Source).Package!;
        _bench.List("read-me.txt", bytes => bytes[0]++);
        var second = store.Import(_bench.Source);
        Assert.True(second.New);
        Assert.NotEqual(first.Folder, second.Package!.Folder);
        Assert.Equal(2, _bench.Here().Length);
        // What plays from the first goes on from there.
        Assert.True(store.TryFind(first.Manifest.Identities()[0], out var location));
        Assert.StartsWith(first.Folder, location, StringComparison.Ordinal);
    }

    /// <summary>The same package again is not copied: an approval that came since is taken to it, and nothing else ever is.</summary>
    [Fact]
    public void ThePackageAgainBringsItsApproval()
    {
        var store = new PackageStore(_bench.Home);
        var first = store.Import(_bench.Source);
        var asks = new List<string>();
        var again = new PackageStore(_bench.Home, new AskedDisk((what, _) => asks.Add(what)));
        PackageBench.Approve(_bench.Source, PackageManifest.HashOf([]));
        var import = again.Import(_bench.Source);
        Assert.Equal((false, false, PackageStanding.None), (import.New, import.ApprovalNew, import.Package!.Standing));
        Assert.DoesNotContain("create", asks);

        PackageBench.Approve(_bench.Source, _bench.Manifest.Hash);
        import = again.Import(_bench.Source);
        Assert.Equal((false, true, PackageStanding.Approved), (import.New, import.ApprovalNew, import.Package!.Standing));
        Assert.Equal(first.Package!.Folder, import.Package.Folder);
        Assert.Equal(PackageStanding.Approved, PackageCheck.Whole(import.Package.Folder).Standing);
        Assert.Equal([Name], _bench.Here());
        Assert.Equal([import.Package], again.Packages.ToArray());

        File.Delete(_bench.At(PackageManifest.ApprovalName));
        import = again.Import(_bench.Source);
        Assert.Equal((false, false, PackageStanding.Approved), (import.New, import.ApprovalNew, import.Package!.Standing));
    }

    /// <summary>A show may play from what is here: it is never replaced, and a person is told what to do.</summary>
    [Fact]
    public void ADamagedCopyIsNamedAndLeftAlone()
    {
        var folder = Import().Package!.Folder;
        PackageBench.Flip(Path.Combine(folder, _bench.First));
        var damaged = File.ReadAllBytes(Path.Combine(folder, _bench.First));
        var import = Import();
        Refused($"delete the folder packages/{Name}", import, Name);
        Assert.Contains(_bench.First, import.Words, StringComparison.Ordinal);
        Assert.Equal(damaged, File.ReadAllBytes(Path.Combine(folder, _bench.First)));

        // A disk that does not answer is no damage, and nobody is told to delete anything.
        import = Import(new AskedDisk((what, path) =>
        {
            if (what == "open" && path.StartsWith(folder, StringComparison.Ordinal) && path.EndsWith(".png", StringComparison.Ordinal))
                throw new IOException("held");
        }));
        Refused("did not give all of it", import, Name);
        Assert.DoesNotContain("delete", import.Words, StringComparison.Ordinal);
    }

    /// <summary>What is wrong with the package as it was given is told from what its way here did to it.</summary>
    [Fact]
    public void AByteThatIsWrongIsSaidWhereItWentWrong()
    {
        PackageBench.Flip(_bench.At(_bench.First));
        Refused($"it is not as its list says: '{_bench.First}' holds other bytes", Import());
        PackageBench.Flip(_bench.At(_bench.First));
        Refused($"it went wrong on the way to this disk: '{_bench.First}'", Import(new RottingDisk(_bench.First)));
        Assert.NotNull(Import().Package);
    }

    private sealed class RottingDisk(string name) : PackageDisk
    {
        public override Stream Create(string path) => path.EndsWith(Path.GetFileName(name), StringComparison.Ordinal) ? new Rotting(path) : base.Create(path);

        private sealed class Rotting(string path) : FileStream(path, FileMode.CreateNew, FileAccess.Write)
        {
            public override void Write(ReadOnlySpan<byte> buffer)
            {
                var bytes = buffer.ToArray();
                bytes[^5] ^= 1;
                base.Write(bytes);
            }
        }
    }

    [Fact]
    public void WhatIsNoWholePackageIsNotCopied()
    {
        var quiet = new AskedDisk((what, _) => Assert.False(what is "folder" or "create"));
        File.WriteAllText(_bench.At("more.txt"), "x");
        Refused("something is in it that is not listed", Import(quiet));
        File.Delete(_bench.At("more.txt"));
        File.WriteAllText(_bench.At(PackageManifest.UnfinishedName), "");
        Refused("it is not whole yet: import it when Patterns has finished it", Import(quiet));
        File.Delete(_bench.At(PackageManifest.UnfinishedName));
        _bench.List(PackageManifest.SetList, list => list.AsSpan().Replace((byte)'8', (byte)'9'));
        Refused("its list is refused", Import(quiet));
        _bench.Say("\"version\": 1", "\"version\": 2");
        Refused("made by a newer Patterns", Import(quiet));
        Assert.False(Directory.Exists(_bench.Home));
    }

    /// <summary>A wrong path is told as one, and not as a package to wait for or a disk to look to.</summary>
    [Fact]
    public void AFolderThatIsNoPackagesSaysWhatItIs()
    {
        PackageImported From(string path) => new PackageStore(_bench.Home).Import(path);
        Refused("there is no folder there", From(_bench.Beside("nowhere")));
        Refused("there is no folder there", From(_bench.At(PackageManifest.FileName)));
        Refused("no patterns-package.json is in that folder: choose the package's own folder, or wait until all of it is copied", From(_bench.At("media")));
    }

    [Fact]
    public void WhatDoesNotFitHereIsRefusedBeforeItIsCopied()
    {
        var manifest = _bench.Manifest;
        var size = manifest.Files.Sum(f => f.Size) + (10L << 30);
        Assert.Null(PackageStore.Limit(manifest, "x", size));
        Assert.Null(PackageStore.Limit(manifest, "x", null));
        Assert.Contains("10.7 GB free", PackageStore.Limit(manifest, "x", size - 1), StringComparison.Ordinal);
        PackageFile huge = new("a", long.MaxValue, "");
        Assert.Contains("the disk has", PackageStore.Limit(manifest with { Files = [huge, huge, huge] }, "x", long.MaxValue), StringComparison.Ordinal);

        var longest = manifest.Files.Max(f => f.Path.Length);
        Assert.Null(PackageStore.Limit(manifest, new string('x', 258 - longest), null));
        Assert.Contains("260 characters", PackageStore.Limit(manifest, new string('x', 259 - longest), null), StringComparison.Ordinal);

        ImmutableArray<PackageOutput> many = [.. Enumerable.Range(0, 1001).Select(n => new PackageOutput($"p{n:D4}", 64, 36))];
        Assert.Null(PackageStore.Limit(manifest with { Outputs = many[..1000] }, "x", null));
        Assert.Contains("1001 outputs", PackageStore.Limit(manifest with { Outputs = many }, "x", null), StringComparison.Ordinal);
        PackageFile people = new(PackageManifest.People, 4 * 1024 * 1024, "");
        Assert.Null(PackageStore.Limit(manifest with { Files = [people] }, "x", null));
        Assert.Contains("list of people", PackageStore.Limit(manifest with { Files = [people with { Size = people.Size + 1 }] }, "x", null), StringComparison.Ordinal);

        Refused("GB free", Import(new FullDisk()));
        Assert.False(Directory.Exists(_bench.Home));
    }

    private sealed class FullDisk : PackageDisk
    {
        public override long? FreeBytes(string folder) => 9L << 30;
    }

    private static readonly string[] Endings = ["full", "refused", "stopped", "crashed"];

    /// <summary>Whatever ends an import at whatever step, there is the whole package or nothing; a crash leaves a folder that the next start
    /// removes.</summary>
    [Fact]
    public void EndedAtAnyStepItLeavesNothing()
    {
        var counted = new AskedDisk();
        Assert.NotNull(Import(counted).Package);
        Directory.Delete(_bench.Home, recursive: true);
        var left = 0;
        foreach (var ending in Endings)
        {
            // Every step near the beginning and the end, where the kinds of step change, and some of the many alike between them.
            for (var at = 1; at <= counted.Asks; at += at < 20 || at > counted.Asks - 40 ? 1 : 7)
            {
                using var stop = new CancellationTokenSource();
                var asked = "";
                AskedDisk? disk = null;
                disk = new AskedDisk((what, _) =>
                {
                    if (disk!.Asks < at || (disk.Asks > at && ending != "crashed"))
                        return;
                    asked = what;
                    if (ending == "stopped")
                        stop.Cancel();
                    else if (ending == "crashed")
                        throw new CrashException();
                    else
                        throw ending == "full" ? new IOException("full", OperatingSystem.IsWindows() ? unchecked((int)0x80070070) : 28) : new UnauthorizedAccessException("refused");
                });
                PackageImported? import = null;
                try
                {
                    import = Import(disk, stop: stop.Token);
                }
                catch (Exception ex) when (ex is OperationCanceledException or CrashException)
                {
                    Assert.Equal(ex is CrashException ? "crashed" : "stopped", ending);
                }
                var here = _bench.Here();
                var why = $"{ending} at {at}, {asked}: {import?.Words} and {string.Join(", ", here)}";
                if (import?.Package is not null)
                    Assert.True(here.SequenceEqual([Name]) && PackageCheck.Whole(import.Package.Folder).State == PackageState.Valid, why);
                else if (ending == "crashed")
                    left += here.Count(n => n.StartsWith(".part-", StringComparison.Ordinal));
                else
                    Assert.True(here.Length == 0, why);
                Assert.True(ending != "full" || asked is not ("folder" or "create" or "land") || import!.Words == "this node's disk is full", why);

                new PackageStore(_bench.Home).Load();
                Assert.DoesNotContain(_bench.Here(), n => n.StartsWith(".part-", StringComparison.Ordinal));
                if (Directory.Exists(_bench.Home))
                    Directory.Delete(_bench.Home, recursive: true);
            }
        }
        Assert.True(left > 40, $"{left} crashes left a folder");
    }

    private sealed class CrashException : InvalidOperationException;

    /// <summary>The start removes what an import left and nothing else, and reads only folders that are what their names say.</summary>
    [Fact]
    public void TheStartTakesNothingThatIsNotOurs()
    {
        var folder = Import().Package!.Folder;
        string[] others = [".part-1234567", ".part-123456789", ".part-ABCDEF01", "my own", "Titles-r3-000000000000"];
        foreach (var other in others.Append(".part-0123abcd"))
            Directory.CreateDirectory(Path.Combine(_bench.Packages, other, "deep"));
        File.WriteAllText(Path.Combine(_bench.Packages, ".part-89abcdef"), "a file");
        File.Copy(Path.Combine(folder, PackageManifest.FileName), Path.Combine(_bench.Packages, "Titles-r3-000000000000", PackageManifest.FileName));
        var store = new PackageStore(_bench.Home);
        store.Load();
        Assert.Equal(folder, Assert.Single(store.Packages).Folder);
        Assert.Equal(others.Append(".part-89abcdef").Append(Name).Order(StringComparer.Ordinal), _bench.Here());
        new PackageStore(_bench.Beside("nowhere")).Load();
        Assert.False(Directory.Exists(_bench.Beside("nowhere")));
    }

    /// <summary>A scanner holds a file of the copy for a moment, and Windows does not rename the folder until then.</summary>
    [Fact]
    public void ANameThatIsHeldIsTriedAgainForAWhile()
    {
        var tries = 0;
        AskedDisk Held(int times) => new((what, _) =>
        {
            if (what == "land" && ++tries <= times)
                throw new UnauthorizedAccessException("held");
        });
        Refused("another program", Import(Held(int.MaxValue)));
        Assert.InRange(tries, 10, 40);
        tries = 0;
        Assert.NotNull(Import(Held(3)).Package);
        Assert.Equal(4, tries);
    }

    [Fact]
    public void WhoeverIsToldMayStopItToTheLast()
    {
        var last = 0;
        Assert.NotNull(Import(progress: _ => last++).Package);
        Directory.Delete(_bench.Home, recursive: true);
        foreach (var at in new[] { 1, last / 2, last })
        {
            using var stop = new CancellationTokenSource();
            var told = 0;
            Assert.Throws<OperationCanceledException>(() => Import(progress: _ =>
            {
                if (++told == at)
                    stop.Cancel();
            }, stop: stop.Token));
            Assert.Equal(at, told);
            Assert.Empty(_bench.Here());
        }
    }

    /// <summary>A folder deleted by hand is not said to be here, and an output another release has too is found there.</summary>
    [Fact]
    public void WhatIsGoneFromTheDiskIsForgotten()
    {
        var isAnswering = true;
        var store = new PackageStore(_bench.Home, new AskedDisk((_, _) =>
        {
            if (!isAnswering)
                throw new IOException("the disk does not answer");
        }));
        var older = store.Import(_bench.Source).Package!;
        _bench.Say("\"release\": 3", "\"release\": 4");
        var newer = store.Import(_bench.Source).Package!;
        var (one, other) = (older.Manifest.Identities()[0], older.Manifest.Identities()[1]);
        string At(string identity) => store.TryFind(identity, out var place) ? Path.GetRelativePath(_bench.Packages, place).Replace('\\', '/') : "";
        var (oldFolder, newFolder) = (Path.GetFileName(older.Folder), Path.GetFileName(newer.Folder));

        Directory.Delete(Path.Combine(older.Folder, "media", "p0001", "64x36"), recursive: true);
        isAnswering = false;
        store.ForgetGone();
        Assert.Equal($"{oldFolder}/media/p0001/64x36", At(one));
        isAnswering = true;
        store.ForgetGone();
        Assert.Equal(($"{newFolder}/media/p0001/64x36", $"{oldFolder}/media/id-1042/64x36"), (At(one), At(other)));
        Assert.Equal([older, newer], store.Packages.ToArray());

        Directory.Delete(older.Folder, recursive: true);
        store.ForgetGone();
        Assert.Equal($"{newFolder}/media/id-1042/64x36", At(other));
        Assert.Equal([newer], store.Packages.ToArray());
        Directory.Delete(newer.Folder, recursive: true);
        store.ForgetGone();
        Assert.Equal(("", "", 0), (At(one), At(other), store.Packages.Length));

        store.Import(_bench.Source);
        Assert.Equal($"{newFolder}/media/p0001/64x36", At(one));
    }

    [Fact]
    public async Task AStillIsFoundAsItsFile()
    {
        var store = new PackageStore(_bench.Home);
        var package = store.Import(_bench.Copy("still", PackageIdentityTests.Still)).Package!;
        Assert.True(store.TryFind(package.Manifest.Identities()[0], out var location));
        Assert.Equal(package.Manifest.Identities()[0], await ContentHasher.ComputeAsync(location));
    }
}
