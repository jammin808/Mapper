using System.Text;
using PlayMap.Core.Drawing;

namespace PlayMap.Core.Tests.Drawing;

/// <summary>The archive of a drawing: what is refused of it and by what words, and what real programs write that is not. The zips are
/// written here in bytes, so that one can lie about itself.</summary>
public sealed class MvrArchiveTests
{
    private static readonly ZipBytes SceneFile = new(DrawingBytes.SceneName, DrawingBytes.Layer(""));

    private static MvrArchive Open(byte[] zip, DrawingLimits? limits = null) => MvrArchive.Open(new MemoryStream(zip), "stage.mvr", limits);

    private static string Refused(byte[] zip, DrawingLimits? limits = null) => Assert.Throws<DrawingRefusedException>(() => Open(zip, limits)).Message;

    private static ReadOnlyMemory<byte> Read(byte[] zip, string name, DrawingLimits? limits = null)
    {
        using var archive = Open(zip, limits);
        return archive.Read(name);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnEntryComesOutAsItWentIn(bool stored)
    {
        var data = Enumerable.Range(0, 200_000).Select(i => (byte)(i * 7 >> 3)).ToArray();
        var zip = DrawingBytes.Zip(new ZipBytes("Wall 1.glb", data) { Stored = stored }, SceneFile);
        Assert.True(Read(zip, "Wall 1.glb").Span.SequenceEqual(data));
        // The name's case may differ, as nothing else can be meant.
        Assert.True(Read(zip, "WALL 1.GLB").Span.SequenceEqual(data));
        using var archive = Open(zip);
        Assert.Equal(SceneFile.Data, archive.ReadScene().ToArray());
        Assert.True(archive.Has("wall 1.glb"));
        Assert.False(archive.Has("wall 2.glb"));
        Assert.Equal("'wall 2.glb' is not in the archive", Assert.Throws<FormatException>(() => archive.Read("wall 2.glb")).Message);
    }

    [Fact]
    public void TheZerosAfterTheSceneAreNotItsOwn()
    {
        using var archive = Open(DrawingBytes.Zip(new ZipBytes(DrawingBytes.SceneName, [.. SceneFile.Data, 0, 0])));
        Assert.Equal(SceneFile.Data, archive.ReadScene().ToArray());
    }

    [Fact]
    public void WhatIsNoArchiveOrHasNoSceneAtItsRootIsNoMvrFile()
    {
        Assert.Equal("stage.mvr is not an MVR file: it is no zip archive, or a damaged one", Refused(new byte[4000]));
        Assert.Equal("stage.mvr is not an MVR file: it is no zip archive, or a damaged one", Refused([]));
        Assert.Equal("stage.mvr is not an MVR file: it is no zip archive, or a damaged one", Refused(DrawingBytes.Zip([SceneFile], saysCount: 3)));
        Assert.Equal("stage.mvr is not an MVR file: no GeneralSceneDescription.xml at its root", Refused(DrawingBytes.Zip(new ZipBytes("a.glb", [1]))));
        Assert.Equal("stage.mvr is not an MVR file: no GeneralSceneDescription.xml at its root",
            Refused(DrawingBytes.Zip(new ZipBytes("venue/" + DrawingBytes.SceneName, [1]))));
    }

    [Theory]
    [InlineData("../x.glb")]
    [InlineData("..\\x.glb")]
    [InlineData("a/../../x.glb")]
    [InlineData("a\\..\\x.glb")]
    [InlineData("..")]
    [InlineData("/x.glb")]
    [InlineData("\\x.glb")]
    [InlineData("\\\\host\\share\\x.glb")]
    [InlineData("C:\\x.glb")]
    [InlineData("c:x.glb")]
    public void AnEntryThatLeadsOutOfTheArchiveRefusesAllOfIt(string name) =>
        Assert.Equal($"stage.mvr names a path outside its folder: '{name}' — nothing was read", Refused(DrawingBytes.Zip(SceneFile, new ZipBytes(name, [1]))));

    [Fact]
    public void AFolderOfARepackedDrawingIsPassedOverAndCounted()
    {
        using var archive = Open(DrawingBytes.Zip(SceneFile, new ZipBytes("__MACOSX/", []), new ZipBytes("__MACOSX/._a..b.glb", [1]), new ZipBytes("a..b.glb", [2]),
            new ZipBytes("sub\\a..b.glb", [3])));
        Assert.Equal(2, archive.InFolders);
        Assert.Equal([2], archive.Read("a..b.glb").ToArray());
    }

    [Fact]
    public void TwoSceneFilesAreBothNamed() =>
        Assert.Equal("stage.mvr holds 2 scene files, 'GeneralSceneDescription.xml' and 'generalscenedescription.XML': which is meant cannot be told",
            Refused(DrawingBytes.Zip(SceneFile, SceneFile with { Name = "generalscenedescription.XML" })));

    [Fact]
    public void TwoEntriesOneNameCanMeanRefuseThatNameAlone()
    {
        using var archive = Open(DrawingBytes.Zip(SceneFile, new ZipBytes("geo1.glb", [1]), new ZipBytes("GEO1.glb", [2]), new ZipBytes("geo2.glb", [3])));
        var e = Assert.Throws<FormatException>(() => archive.Read("geo1.glb"));
        Assert.Equal("'geo1.glb' can mean 'geo1.glb' and 'GEO1.glb': which is meant cannot be told", e.Message);
        Assert.Equal([3], archive.Read("geo2.glb").ToArray());
    }

    [Fact]
    public void AFilePastTheBytesTakenIsRefusedUnread() =>
        Assert.Equal("stage.mvr is 1,234 bytes — a drawing is at most 1,000", Refused(new byte[1234], new DrawingLimits { FileBytes = 1000 }));

    [Fact]
    public void TheNumberOfEntriesIsHeldBeforeTheListIsBuilt()
    {
        var many = Enumerable.Range(0, 30).Select(i => new ZipBytes($"{i}.glb", [])).Prepend(SceneFile).ToArray();
        var limits = new DrawingLimits { Entries = 30 };
        Assert.Equal("stage.mvr holds 31 files — a drawing holds at most 30", Refused(DrawingBytes.Zip(many), limits));
        // An end record that says fewer than there are, and one that says more than any list holds.
        Assert.Equal("stage.mvr holds 31 files — a drawing holds at most 30", Refused(DrawingBytes.Zip(many, saysCount: 5), limits));
        Assert.Equal("stage.mvr holds 5,000,000,000 files — a drawing holds at most 20,000", Refused(DrawingBytes.Zip([SceneFile], saysCount: 5_000_000_000)));
        Assert.StartsWith("stage.mvr has a list of files longer than 2,000 bytes", Refused(DrawingBytes.Zip([.. many, new ZipBytes(new string('n', 3000), [])]),
            new DrawingLimits { SceneBytes = 2000 }), StringComparison.Ordinal);
        using var archive = Open(DrawingBytes.Zip(many));
        Assert.True(archive.Has("29.glb"));
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    [InlineData(false, false, false)]
    public void AnArchiveWhoseTwoEndsTellOfTwoListsIsRefusedBeforeEitherIsBuilt(bool disk, bool count, bool at)
    {
        var many = Enumerable.Range(0, 30).Select(i => new ZipBytes($"{i}.glb", [])).Prepend(SceneFile).ToArray();
        Assert.Equal("stage.mvr is not an MVR file: it is no zip archive, or a damaged one", Refused(DrawingBytes.TwoEnds(many, 1, disk, count, at)));
        // Told of one list, whichever of them says it, the archive is read, and held to the most.
        var one = DrawingBytes.TwoEnds(many, many.Length, disk, count, at);
        using var archive = Open(one);
        Assert.True(archive.Has("29.glb"));
        Assert.Equal("stage.mvr holds 31 files — a drawing holds at most 30", Refused(one, new DrawingLimits { Entries = 30 }));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public void ASceneInTwoByteLettersKeepsItsLastOne(bool bigEndian, bool marked)
    {
        var letters = new UnicodeEncoding(bigEndian, marked);
        byte[] scene = [.. letters.GetPreamble(), .. letters.GetBytes(DrawingBytes.Layer("").Replace("UTF-8", "UTF-16", StringComparison.Ordinal))];
        for (var zeros = 0; zeros < 4; zeros++)
        {
            using var archive = Open(DrawingBytes.Zip(new ZipBytes(DrawingBytes.SceneName, [.. scene, .. new byte[zeros]])));
            Assert.Equal(scene, archive.ReadScene().ToArray());
            Assert.Equal("Stage", Assert.Single(MvrScene.Read(archive.ReadScene(), "stage.mvr").Layers).Name);
        }
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(100u, false)]
    [InlineData(4_000_000_000u, false)]
    [InlineData(100u, true)]
    public void WhatAnEntryUnpacksToIsCountedAndNeverTakenFromItsHeader(uint? says, bool stored)
    {
        // Four megabytes of nothing pack into a few kilobytes, whatever the header makes of them.
        var bomb = DrawingBytes.Zip(SceneFile, new ZipBytes("bomb.3ds", new byte[4 << 20]) { SaysLength = says, Stored = stored });
        var before = GC.GetAllocatedBytesForCurrentThread();
        var e = Assert.ThrowsAny<FormatException>(() => Read(bomb, "bomb.3ds", new DrawingLimits { EntryBytes = 1 << 20 }));
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 6 << 20);
        // One packed is read no further than its header says, which is not what was packed; one stored is read to its end.
        Assert.Equal(says == 100u && !stored ? "'bomb.3ds' is damaged: what it unpacks to is not what was packed"
            : "stage.mvr holds more than 1,048,576 bytes in 'bomb.3ds', which is the most taken", e.Message);
    }

    [Fact]
    public void EverythingReadIsCountedTogetherAndEachEntryOnce()
    {
        var zip = DrawingBytes.Zip(SceneFile, new ZipBytes("a.3ds", new byte[1000]), new ZipBytes("b.3ds", new byte[1000]));
        using var archive = Open(zip, new DrawingLimits { AllBytes = 1999 });
        Assert.Equal((1000, 1000), (archive.Read("a.3ds").Length, archive.Read("a.3ds").Length));
        Assert.Equal("stage.mvr unpacks to more than 1,999 bytes in all, which is the most taken",
            Assert.Throws<DrawingRefusedException>(() => archive.Read("b.3ds")).Message);
        using var scene = Open(zip, new DrawingLimits { SceneBytes = 200 });
        Assert.StartsWith("stage.mvr holds more than 200 bytes in 'GeneralSceneDescription.xml'",
            Assert.Throws<DrawingRefusedException>(() => scene.ReadScene()).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnEntryThatCannotBeUnpackedIsThatEntrysFault()
    {
        using var archive = Open(DrawingBytes.Zip(SceneFile, new ZipBytes("locked.3ds", [1, 2, 3]) { Encrypted = true },
            new ZipBytes("lzma.3ds", [1, 2, 3]) { SaysMethod = 14 }, new ZipBytes("bent.3ds", Encoding.ASCII.GetBytes("some bytes of a shape")) { Damaged = true, Stored = true }));
        string Fault(string name)
        {
            var e = Assert.ThrowsAny<FormatException>(() => archive.Read(name));
            Assert.IsNotType<DrawingRefusedException>(e);
            return e.Message;
        }
        Assert.Equal("'locked.3ds' is encrypted, which MVR does not allow", Fault("locked.3ds"));
        Assert.Equal("'lzma.3ds' cannot be unpacked: it is damaged, or packed in a way MVR does not allow", Fault("lzma.3ds"));
        Assert.Equal("'bent.3ds' is damaged: what it unpacks to is not what was packed", Fault("bent.3ds"));
        // The scene is no piece: without it there is no drawing.
        using var bent = Open(DrawingBytes.Zip(SceneFile with { Encrypted = true }));
        Assert.Equal("stage.mvr: 'GeneralSceneDescription.xml' is encrypted, which MVR does not allow", Assert.Throws<DrawingRefusedException>(() => bent.ReadScene()).Message);
    }

    [Fact]
    public void AStrangersNameIsShownShortAndWithNothingThatTurnsTheLine()
    {
        Assert.Equal("a?b?c?d", DrawingWords.Shown("a\u202Eb\nc\0d"));
        Assert.Equal(new string('x', 79) + "…", DrawingWords.Shown(new string('x', 79) + "\U0001F600tail"));
    }
}
