using System.Globalization;
using System.Runtime.CompilerServices;
using PlayMap.Core.Media;
using PlayMap.Core.Model;
using PlayMap.Media.Sources;

namespace PlayMap.Media.Tests;

/// <summary>A set of lower thirds as Patterns wrote it. <c>Fixtures/patterns-set</c> is one, whole and unchanged: Patterns' own command-line
/// export (tools/Patterns.LowerThirds at its f2667ac) of a made-up design, twelve pictures of 960 × 540 at 50 a second, whose words name
/// nobody. It imports with its rate, and one that is not whole is refused by name.</summary>
public sealed class PatternsSetTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("playmap-patterns-");
    private readonly ContentHasher _hasher = new();

    public void Dispose() => _dir.Delete(recursive: true);

    private static string Fixture([CallerFilePath] string here = "") => Path.Combine(Path.GetDirectoryName(here)!, "Fixtures", "patterns-set");

    /// <summary>The set copied where a test may spoil it: its folder and its pictures'.</summary>
    private (string Set, string Pictures) Copy(string name = "set")
    {
        var set = Path.Combine(_dir.FullName, name);
        foreach (var file in Directory.EnumerateFiles(Fixture(), "*", SearchOption.AllDirectories))
        {
            var to = Path.Combine(set, Path.GetRelativePath(Fixture(), file));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(file, to);
        }
        return (set, Path.Combine(set, "p0001", "960x540"));
    }

    private Task<MediaImport> Import(string location) => MediaLibrary.ImportAsync(location, _hasher);

    private static string Picture(string pictures, int n) => ImageSequence.Resolve(pictures)[n];

    private async Task Refused(string location, string words)
    {
        var import = await Import(location);
        Assert.Equal((MediaKind.ImageSequence, "", words), (import.Kind, import.ContentHash, import.Message));
        var check = await MediaLibrary.CheckAsync(import.ToItem("md_1"), null, _hasher);
        Assert.Equal((false, true, words), (check.Ready, check.Present, check.Problem));
    }

    [Fact]
    public async Task ItImportsWithTheRateItWasMadeAt()
    {
        var (set, pictures) = Copy();
        var import = await Import(pictures);
        Assert.True(import.Ok, import.Message);
        Assert.Equal(("50/1", 240_000_000L, 12L, ""), (import.Info.FrameRate, import.Info.DurationNs, SequenceRate.Count(import.Info), import.Note));
        Assert.Equal((960, 540, true), (import.Info.Width, import.Info.Height, import.Info.HasAlpha));
        Assert.True((await MediaLibrary.CheckAsync(import.ToItem("md_1"), null, _hasher)).Ready);
        // The same pictures named by their pattern are the same media.
        var name = Path.GetFileName(Picture(pictures, 0));
        var pattern = await Import(Path.Combine(pictures, name.Replace("_00000.", "_%05d.", StringComparison.Ordinal)));
        Assert.Equal((import.ContentHash, "50/1"), (pattern.ContentHash, pattern.Info.FrameRate));
        // Without its list the rate is nobody's to know.
        File.Delete(Path.Combine(set, PatternsExportList.FileName));
        var bare = await Import(pictures);
        Assert.Equal((import.ContentHash, "", 480_000_000L), (bare.ContentHash, bare.Info.FrameRate, bare.Info.DurationNs));
    }

    [Fact]
    public async Task ASetThatIsNotWholeIsRefusedByName()
    {
        var (_, pictures) = Copy("gone");
        var last = Picture(pictures, 11);
        var name = Path.GetFileName(last);
        File.Delete(last);
        await Refused(pictures, name + " is in Patterns' list and not in the folder — copy the set again, then import it again");

        (_, pictures) = Copy("short");
        var third = Picture(pictures, 3);
        var whole = new FileInfo(third).Length;
        using (var cut = new FileStream(third, FileMode.Open, FileAccess.Write))
            cut.SetLength(whole - 1);
        await Refused(pictures, string.Create(CultureInfo.InvariantCulture, $"{Path.GetFileName(third)} is {whole - 1} bytes and Patterns' list says {whole} — copy the set again, then import it again"));

        (var set, pictures) = Copy("writing");
        await File.WriteAllTextAsync(Path.Combine(set, PatternsExportList.UnfinishedName), "Patterns was writing lower thirds here.");
        await Refused(pictures, "Patterns has not finished this set — import it again when it has");
    }

    /// <summary>The same set as the next version lists it: more fields, and its person's folder named by an id.</summary>
    [Fact]
    public async Task ASetOfTheNextVersionIsReadTheSame()
    {
        var (set, old) = Copy();
        var hash = (await Import(old)).ContentHash;
        var list = Path.Combine(set, PatternsExportList.FileName);
        Directory.Move(Path.Combine(set, "p0001"), Path.Combine(set, "id-1042"));
        await File.WriteAllTextAsync(list, (await File.ReadAllTextAsync(list)).Replace("\"version\": 1", "\"parts\": { \"files\": { \"a\": \"b\" } },\n  \"version\": 2", StringComparison.Ordinal)
            .Replace("p0001/", "id-1042/", StringComparison.Ordinal));
        var pictures = Path.Combine(set, "id-1042", "960x540");
        var import = await Import(pictures);
        Assert.Equal((true, hash, "50/1", ""), (import.Ok, import.ContentHash, import.Info.FrameRate, import.Note));
        var gone = Picture(pictures, 4);
        File.Delete(gone);
        await Refused(pictures, Path.GetFileName(gone) + " is in Patterns' list and not in the folder — copy the set again, then import it again");
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public async Task TheListIsLookedForInThePicturesFolderAndTheTwoAbove(int up, bool read)
    {
        var pictures = Directory.CreateDirectory(Path.Combine(_dir.FullName, "a", "b", "c", "d")).FullName;
        var from = Path.Combine(Fixture(), "p0001", "960x540");
        foreach (var file in Directory.EnumerateFiles(from))
            File.Copy(file, Path.Combine(pictures, Path.GetFileName(file)));
        var under = string.Concat(new[] { "b/", "c/", "d/" }[(3 - up)..]);
        var list = await File.ReadAllTextAsync(Path.Combine(Fixture(), PatternsExportList.FileName));
        var at = Path.GetFullPath(Path.Combine([pictures, .. Enumerable.Repeat("..", up)]));
        await File.WriteAllTextAsync(Path.Combine(at, PatternsExportList.FileName), list.Replace("p0001/960x540/", under, StringComparison.Ordinal));
        // The list stands among its set's own files, and it names those too.
        File.Copy(Path.Combine(Fixture(), "people.csv"), Path.Combine(at, "people.csv"));
        Assert.Equal(read ? "50/1" : "", (await Import(pictures)).Info.FrameRate);
        await File.WriteAllTextAsync(Path.Combine(at, PatternsExportList.UnfinishedName), "");
        Assert.Equal(!read, (await Import(pictures)).Ok);
    }

    [Fact]
    public async Task AListThatIsNoneToGoByIsSaidAndThePicturesImport()
    {
        var (set, pictures) = Copy();
        var list = Path.Combine(set, PatternsExportList.FileName);
        var text = await File.ReadAllTextAsync(list);
        await File.WriteAllTextAsync(list, text.Replace("\"version\": 1", "\"version\": 3", StringComparison.Ordinal));
        var later = await Import(pictures);
        Assert.Equal((true, "", "patterns-export.json is not used: it is version 3, and versions 1 to 2 are read here"), (later.Ok, later.Info.FrameRate, later.Note));
        // Nor is a file outside the folder looked at: the list that names one is no list.
        await File.WriteAllTextAsync(list, text.Replace("\"files\": {", "\"files\": {\n    \"../secret.txt\": 1,", StringComparison.Ordinal));
        var outside = await Import(pictures);
        Assert.Equal((true, "", "patterns-export.json is not used: it names a file outside its set"), (outside.Ok, outside.Info.FrameRate, outside.Note));
        // What the names lack is said beside it.
        File.Delete(Picture(pictures, 5));
        Assert.Equal("1 picture missing, first 00005; patterns-export.json is not used: it names a file outside its set", (await Import(pictures)).Note);
    }
}
