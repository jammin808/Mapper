using PlayMap.Core.Media.Packages;
using PlayMap.Media.Packages;

namespace PlayMap.Media.Tests.Packages;

/// <summary>Whether two releases mean the same person: an id says so by itself, a number only where both have the same name there.</summary>
public sealed class PackagePeopleTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("playmap-people-");
    private int _made;

    public void Dispose() => _dir.Delete(recursive: true);

    private PackagePeople People(string csv, bool listed = true)
    {
        var folder = Path.Combine(_dir.FullName, $"{++_made}");
        Directory.CreateDirectory(Path.Combine(folder, "media"));
        File.WriteAllText(Path.Combine(folder, "media", "people.csv"), csv);
        var bytes = File.ReadAllBytes(Path.Combine(folder, "media", "people.csv"));
        var manifest = PackageManifest.Read(File.ReadAllBytes(Path.Combine(PackageIdentityTests.Fixture(), PackageManifest.FileName))).Manifest!;
        return PackagePeople.Of(new StoredPackage(folder, manifest with
        {
            Files = [new PackageFile(PackageManifest.People, bytes.Length, PackageManifest.HashOf(listed ? bytes : []))],
        }, PackageStanding.None));
    }

    private const string Head = "\uFEFFNumber,Name,Role,Company\r\n";

    [Fact]
    public void ANumberIsAPersonWhereBothHaveTheSameName()
    {
        var three = People(Head + "p0001,Ada Quill,Chair,X\r\np0002,\"Lark, \"\"Bo\"\"\",,\r\np0003,Mara Fenn,,\r\nid-7,Bo,,\r\n");
        var four = People(Head + "p0001,Ada Quill,Speaker,Y\r\np0002,\"Lark, \"\"Bo\"\"\",\"a\r\nb\",\r\np0003,Mara Fen,,\r\nid-7,Boo,,\r\n");
        Assert.True(three.Same(four, "p0001"));
        Assert.True(three.Same(four, "p0002"));
        Assert.False(three.Same(four, "p0003"));
        Assert.False(three.Same(four, "p0004"));
        Assert.True(three.Same(four, "id-7"));
        // The columns are found by their heads, and a column more is no other person.
        Assert.True(three.Same(People("Name,Extra,Number\r\nMara Fenn,1,p0003\r\n"), "p0003"));
    }

    [Fact]
    public void ANameThatIsThereTwiceIsNobodys()
    {
        var three = People(Head + "p0001,Ada Quill,,\r\np0002,John Smith,Chair,\r\n");
        var four = People(Head + "p0001,Ada Quill,,\r\np0002,John Smith,Auditor,\r\nid-7,John Smith,Chair,\r\n");
        Assert.False(three.Same(four, "p0002"));
        Assert.False(four.Same(three, "p0002"));
        Assert.False(four.Same(four, "p0002"));
        Assert.True(three.Same(four, "p0001"));
    }

    [Fact]
    public void AListThatNamesNobodyMakesNobodyTheSame()
    {
        const string Row = "p0001,Ada Quill,,\r\n";
        var good = People(Head + Row);
        Assert.True(good.Same(good, "p0001"));
        Assert.All(new[] { People(Head + Row, listed: false), People(Head + Row + Row), People(Row), People(""), People(Head + "p0001,,,\r\n"), People(Head + "p0001\r\n") },
            none =>
            {
                Assert.False(none.Same(none, "p0001"));
                Assert.False(good.Same(none, "p0001"));
            });
        Assert.DoesNotContain("Quill", good.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void ThePeopleOfThePackageAsItWasMade()
    {
        var folder = PackageIdentityTests.Fixture();
        var manifest = PackageManifest.Read(File.ReadAllBytes(Path.Combine(folder, PackageManifest.FileName))).Manifest!;
        var people = PackagePeople.Of(new StoredPackage(folder, manifest, PackageStanding.None));
        Assert.True(people.Same(people, "p0001"));
        Assert.True(people.Same(People(Head + "p0001,Ada Quill,,\r\n"), "p0001"));
    }
}
