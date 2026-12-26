using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace PlayMap.Media.Tests;

/// <summary>What a sequence's hash is and costs: its identity is each picture's name and hash in order, and the cache keeps one entry for
/// all of them, so a second look reads the folder's listing alone and a clip's entry is never pushed out by pictures.</summary>
public sealed class SequenceHashTests : IDisposable
{
    private static readonly DateTime Then = new(2026, 5, 4, 3, 2, 1, DateTimeKind.Utc);
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("playmap-seqhash-");

    public void Dispose() => _dir.Delete(recursive: true);

    private string Folder(string name, int count, Func<int, string> bytes)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_dir.FullName, name)).FullName;
        for (var i = 0; i < count; i++)
        {
            var path = Path.Combine(folder, "s_" + i.ToString("D5", CultureInfo.InvariantCulture) + ".png");
            File.WriteAllBytes(path, Encoding.ASCII.GetBytes(bytes(i)));
            File.SetLastWriteTimeUtc(path, Then);
        }
        return folder;
    }

    private HashCache Cache() => new(Path.Combine(_dir.FullName, "cache.json"));

    /// <summary>The identity every project already holds: this literal is what the same folder's import gave when each picture had a cache
    /// entry of its own.</summary>
    [Fact]
    public async Task TheHashOfAFolderIsWhatItWas()
    {
        var folder = Folder("known", 3, i => "picture " + i.ToString(CultureInfo.InvariantCulture));
        using var cache = Cache();
        var import = await MediaLibrary.ImportAsync(folder, new ContentHasher(cache));
        Assert.Equal(("sha256:2d1c5fc601ee4e620c5e5ae6fa18748972a6433e86ed6b9ecc4f4c0d7e863aac", 27L), (import.ContentHash, import.SizeBytes));
    }

    [Fact]
    public async Task FiveHundredPicturesAreOneEntryAndOneSaveAndASecondLookReadsNone()
    {
        var folder = Folder("five", 500, i => i.ToString("D3", CultureInfo.InvariantCulture));
        using var cache = Cache();
        var hasher = new ContentHasher(cache);
        var files = ImageSequence.Resolve(folder);
        var (hash, size) = await hasher.HashSequenceAsync(folder, files);
        Assert.Equal((1L, 1, 1500L), (cache.Saves, cache.Count, size));
        // The same size and time with other bytes: only a look at the listing gives the first answer again.
        File.WriteAllBytes(files[3], "abc"u8.ToArray());
        File.SetLastWriteTimeUtc(files[3], Then);
        Assert.Equal((hash, size), await hasher.HashSequenceAsync(folder, files));
        Assert.Equal((1L, 1L), (cache.Saves, cache.Hits));
        using var again = Cache();
        Assert.Equal((hash, size), await new ContentHasher(again).HashSequenceAsync(folder, files));
        Assert.Equal((0L, 1L), (again.Saves, again.Hits));
    }

    [Theory]
    [InlineData("size")]
    [InlineData("time")]
    [InlineData("name")]
    [InlineData("gone")]
    public async Task APictureThatChangedIsHashedAnew(string what)
    {
        var folder = Folder(what, 4, _ => "same");
        using var cache = Cache();
        var hasher = new ContentHasher(cache);
        var before = (await hasher.HashSequenceAsync(folder, ImageSequence.Resolve(folder))).Hash;
        var path = Path.Combine(folder, "s_00002.png");
        switch (what)
        {
            case "size":
                File.WriteAllText(path, "longer");
                File.SetLastWriteTimeUtc(path, Then);
                break;
            case "time":
                File.WriteAllText(path, "emas");
                File.SetLastWriteTimeUtc(path, Then.AddSeconds(2));
                break;
            case "name":
                File.Move(path, Path.Combine(folder, "s_00009.png"));
                break;
            default:
                File.Delete(path);
                break;
        }
        var files = ImageSequence.Resolve(folder);
        var after = (await hasher.HashSequenceAsync(folder, files)).Hash;
        Assert.NotEqual(before, after);
        Assert.Equal((await new ContentHasher().HashSequenceAsync(folder, files)).Hash, after);
        Assert.Equal((0L, 1), (cache.Hits, cache.Count));
    }

    [Fact]
    public async Task AClipsEntryOutlivesASequenceOfTwentyThousand()
    {
        var clip = Path.Combine(_dir.FullName, "old.mov");
        await File.WriteAllTextAsync(clip, "a clip");
        File.SetLastWriteTimeUtc(clip, new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        using var cache = Cache();
        var hasher = new ContentHasher(cache);
        var hash = await hasher.HashAsync(clip);
        var folder = Folder("many", 20_000, _ => "x");
        await hasher.HashSequenceAsync(folder, ImageSequence.Resolve(folder));
        Assert.Equal(2, cache.Count);
        Assert.Equal(hash, await hasher.HashAsync(clip));
        Assert.Equal(1, cache.Hits);
    }

    /// <summary>A link has a size and a time of its own, which stay when the file it leads to is another: what a link gives is told by that
    /// file's, for a picture and for a clip.</summary>
    [LinuxFact]
    public async Task ALinkIsKnownByTheFileItLeadsTo()
    {
        var kept = Folder("kept", 2, i => "picture " + i.ToString(CultureInfo.InvariantCulture));
        var folder = Directory.CreateDirectory(Path.Combine(_dir.FullName, "links")).FullName;
        foreach (var file in ImageSequence.Resolve(kept))
            File.CreateSymbolicLink(Path.Combine(folder, Path.GetFileName(file)), file);
        using var cache = Cache();
        var hasher = new ContentHasher(cache);
        var clip = Path.Combine(folder, "s_00001.png");
        var one = await hasher.HashAsync(clip);
        var before = await hasher.HashSequenceAsync(folder, ImageSequence.Resolve(folder));
        Assert.Equal(await new ContentHasher().HashSequenceAsync(kept, ImageSequence.Resolve(kept)), before);
        Assert.Equal(18, before.Size);

        await File.WriteAllTextAsync(Path.Combine(kept, "s_00001.png"), "another");
        Assert.NotEqual(one, await hasher.HashAsync(clip));
        var after = await hasher.HashSequenceAsync(folder, ImageSequence.Resolve(folder));
        Assert.NotEqual(before.Hash, after.Hash);
        Assert.Equal((0L, 16L), (cache.Hits, after.Size));

        File.Delete(Path.Combine(kept, "s_00001.png"));
        await Assert.ThrowsAnyAsync<FileNotFoundException>(() => hasher.HashAsync(clip));
        await Assert.ThrowsAnyAsync<Exception>(() => hasher.HashSequenceAsync(folder, ImageSequence.Resolve(folder)));
    }

    /// <summary>The cache file is anybody's to spoil: whatever is in it, the node starts, and keeps the rows that are whole.</summary>
    [Theory]
    [InlineData("", 0)]
    [InlineData("null", 0)]
    [InlineData("[]", 0)]
    [InlineData("""{"version":1,"entries":null}""", 0)]
    [InlineData("""{"version":1,"entries":[null]}""", 0)]
    [InlineData("""{"version":1,"entries":[null,{"size":1},{"path":"/a","size":1,"mtime":1,"hash":null},{"path":"/b","size":1,"mtime":1,"hash":"HASH"}]}""", 1)]
    public void ADamagedCacheKeepsItsWholeRows(string text, int rows)
    {
        var file = Path.Combine(_dir.FullName, "spoiled.json");
        File.WriteAllText(file, text.Replace("HASH", ContentHasher.Prefix + new string('a', 64), StringComparison.Ordinal));
        using var cache = new HashCache(file);
        Assert.Equal(rows, cache.Count);
    }

    /// <summary>A picture written while the others are read: what was read has a hash, but no later look may take it for what is there.</summary>
    [Fact]
    public async Task PicturesThatMoveUnderTheHashAreNotRemembered()
    {
        var folder = Folder("moving", 3, _ => "same");
        using var cache = Cache();
        var files = ImageSequence.Resolve(folder);
        await new ContentHasher(cache).HashSequenceAsync(folder, files, new Told(done =>
        {
            if (done < 0.5)
                File.WriteAllText(files[0], "longer");
        }));
        Assert.Equal((0, 0L), (cache.Count, cache.Saves));
    }

    [Fact]
    public void EveryStampIsATimeTheCacheCanKeep()
    {
        var most = new byte[SHA256.HashSizeInBytes];
        Array.Fill(most, (byte)0xFF);
        Assert.Equal((1L << 61) - 1, ContentHasher.Stamp(most).Ticks);
        Assert.Equal(0, ContentHasher.Stamp(new byte[SHA256.HashSizeInBytes]).Ticks);
    }

    private sealed class Told(Action<double> heard) : IProgress<double>
    {
        public void Report(double value) => heard(value);
    }
}
