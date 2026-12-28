using System.Runtime.CompilerServices;
using PlayMap.Core.Media;
using PlayMap.Core.Media.Packages;

namespace PlayMap.Media.Tests.Packages;

/// <summary>What a package's list says its media are, beside the hasher that says what they are. <c>Fixtures/patterns-package</c>,
/// <c>patterns-package-still</c> and <c>patterns-package-wide</c> are packages whole and unchanged: Patterns' own command-line tool
/// (tools/Patterns.LowerThirds at its e07cd75) made them, of made-up people. The first is 28 pictures a person of 64 × 36 at 24 a second, the
/// second one still of one of them, the third a person's 9 pictures of 960 × 540 at 60000/1001 for the node's renderer to draw.</summary>
public sealed class PackageIdentityTests
{
    internal const string Sequence = "patterns-package", Still = "patterns-package-still";

    internal static string Fixture(string name = Sequence, [CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "Fixtures", name));

    private static PackageManifest Read(string name)
    {
        var read = PackageManifest.Read(File.ReadAllBytes(Path.Combine(Fixture(name), PackageManifest.FileName)));
        Assert.Null(read.Refusal);
        Assert.Empty(read.Unknown);
        return read.Manifest!;
    }

    [Fact]
    public async Task ASequencesIdentityIsTheHashersOwn()
    {
        var manifest = Read(Sequence);
        Assert.Equal(("Titles", 3, 28, 2, false), (manifest.Name, manifest.Release, manifest.Frames, manifest.Outputs.Length, manifest.IsStill));
        var identities = manifest.Identities();
        for (var i = 0; i < identities.Length; i++)
        {
            var folder = Path.Combine(Fixture(), manifest.Outputs[i].Folder);
            Assert.Equal((await new ContentHasher().HashSequenceAsync(folder, ImageSequence.Resolve(folder))).Hash, identities[i]);
        }
        Assert.NotEqual(identities[0], identities[1]);
    }

    [Fact]
    public async Task AStillsIdentityIsItsFilesHash()
    {
        var manifest = Read(Still);
        Assert.Equal(("Stills", 1, true), (manifest.Name, manifest.Frames, manifest.IsStill));
        var picture = Path.Combine(Fixture(Still), manifest.PictureOf(Assert.Single(manifest.Outputs), 0));
        Assert.Equal(await ContentHasher.ComputeAsync(picture), Assert.Single(manifest.Identities()));
    }

    /// <summary>Who has just read the pictures says what they are, and nobody reads them again for it.</summary>
    [Theory]
    [InlineData(Sequence)]
    [InlineData(Still)]
    public async Task AnIdentityThatWasCheckedIsRememberedAndNotSaved(string name)
    {
        using var bench = new PackageBench();
        var folder = bench.Copy("copy", name);
        var manifest = Read(name);
        var output = manifest.Outputs[0];
        var at = Path.Combine(folder, manifest.IsStill ? manifest.PictureOf(output, 0) : output.Folder);
        var size = manifest.Files.Where(f => f.Path.StartsWith(output.Folder + "/", StringComparison.Ordinal)).Sum(f => f.Size);
        var said = "sha256:" + new string('2', 64);
        using var cache = new HashCache(bench.Beside("cache.json"));
        var hasher = new ContentHasher(cache);

        // What is there is not what was read, or nothing is.
        hasher.Remember(at, said, size + 1);
        hasher.Remember(bench.Beside("nowhere"), said, size);
        Assert.Equal(0, cache.Count);

        hasher.Remember(at, said, size);
        Assert.Equal(said, manifest.IsStill ? await hasher.HashAsync(at) : (await hasher.HashSequenceAsync(at, ImageSequence.Resolve(at))).Hash);
        Assert.Equal((1L, 0L), (cache.Hits, cache.Saves));
    }

    /// <summary>The two lists of a package that Patterns made say the same.</summary>
    [Theory]
    [InlineData(Sequence)]
    [InlineData(Still)]
    [InlineData("patterns-package-wide")]
    public void ThePackageAndItsSetAgree(string name) =>
        Assert.Null(Read(name).Disagreement(File.ReadAllBytes(Path.Combine(Fixture(name), PackageManifest.SetList))));
}
