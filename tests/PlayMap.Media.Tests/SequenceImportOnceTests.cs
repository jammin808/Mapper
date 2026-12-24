using System.Diagnostics;
using System.Globalization;
using PlayMap.Core.Mapping;
using PlayMap.Core.Model;

namespace PlayMap.Media.Tests;

/// <summary>One import judges, counts and hashes one look at a folder: pictures that come, go or change while it runs refuse it, a picture
/// that cannot be read refuses it by name, and a refused import stays refused, with words that lead out, whatever the folder holds
/// later.</summary>
public sealed class SequenceImportOnceTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("playmap-once-");
    private readonly ContentHasher _hasher = new();

    public void Dispose() => _dir.Delete(recursive: true);

    private string Folder(params string[] pictures)
    {
        foreach (var name in pictures)
            Picture(name);
        return _dir.FullName;
    }

    private string At(string name) => Path.Combine(_dir.FullName, name);

    private void Picture(string name, int width = 4) => File.WriteAllBytes(At(name), PngWriter.Gray8(new byte[width * 4], width, 4));

    private void Spoil(string how)
    {
        switch (how)
        {
            case "more":
                Folder("s_00002.png", "s_00003.png", "s_00004.png");
                break;
            case "another run":
                Picture("other_001.png");
                break;
            case "the same number":
                Picture("s_1.png");
                break;
            case "gone":
                File.Delete(At("s_00001.png"));
                break;
            default:
                Picture("s_00001.png", width: 90);
                break;
        }
    }

    private static async Task Refused(MediaImport import, string words, ContentHasher hasher, string? later = null)
    {
        Assert.Equal((false, MediaKind.ImageSequence, "", MediaInfo.Unknown, words), (import.Ok, import.Kind, import.ContentHash, import.Info, import.Message));
        var check = await MediaLibrary.CheckAsync(import.ToItem("md_1"), null, hasher);
        Assert.Equal((true, false, false, later ?? words), (check.Present, check.HashVerified, check.Decodable, check.Problem));
    }

    private const string Whole = "it was refused when it was imported; its pictures are whole now — import it again";

    [Theory]
    [InlineData("probe", "more", "2 pictures, now 5", Whole)]
    [InlineData("hash", "more", "2 pictures, now 5", Whole)]
    [InlineData("probe", "another run", "2 pictures, now 3", "two sequences here: other_%03d.png (1) and s_%05d.png (2) — import one by its pattern")]
    [InlineData("probe", "the same number", "2 pictures, now 3", "two pictures have the same number: s_00001.png and s_1.png")]
    [InlineData("probe", "gone", "2 pictures, now 1", Whole)]
    [InlineData("probe", "changed", "a picture in it is another now", Whole)]
    [InlineData("hash", "changed", "a picture in it is another now", Whole)]
    public async Task AFolderThatChangesUnderItsImportIsRefused(string stage, string how, string change, string later)
    {
        var folder = Folder("s_00000.png", "s_00001.png");
        var import = await MediaLibrary.ImportAsync(folder, _hasher, new Told(at =>
        {
            if (at == new ImportProgress(stage, 1))
                Spoil(how);
        }));
        await Refused(import, $"the folder changed while it was imported ({change}) — import it again", _hasher, later);
        if (later != Whole)
            return;
        // The way back is the one the words name.
        var again = await MediaLibrary.ImportAsync(folder, _hasher);
        Assert.True(again.Ok, again.Message);
        Assert.True((await MediaLibrary.CheckAsync(again.ToItem("md_2"), null, _hasher)).Ready);
    }

    [Fact]
    public async Task APictureAnotherProgramHoldsRefusesTheImportByName()
    {
        var folder = Folder("s_1.png", "s_2.png", "s_3.png");
        using (new FileStream(At("s_3.png"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await Refused(await MediaLibrary.ImportAsync(folder, _hasher), "s_3.png cannot be read — copy it again, then import it again", _hasher, Whole);
        }
        var item = (await MediaLibrary.ImportAsync(folder, _hasher)).ToItem("md_1");
        // A whole import whose picture is held later is checked with the words, and is what it was once the picture is let go.
        using (new FileStream(At("s_3.png"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var held = await MediaLibrary.CheckAsync(item, null, _hasher);
            Assert.Equal((true, false, "s_3.png cannot be read"), (held.Present, held.Ready, held.Problem));
        }
        Assert.True((await MediaLibrary.CheckAsync(item, null, _hasher)).Ready);
    }

    [LinuxFact]
    public async Task ALinkToNothingAndANameThatIsNoTextRefuseTheImportByName()
    {
        const string again = " cannot be read — copy it again, then import it again";
        var folder = Folder("s_1.png", "s_2.png");
        File.CreateSymbolicLink(At("s_3.png"), At("nowhere.png"));
        await Refused(await MediaLibrary.ImportAsync(folder, _hasher), "s_3.png" + again, _hasher);
        foreach (var name in new[] { "s_1.png", "s_2.png", "s_3.png" })
            File.Delete(At(name));
        // A name whose bytes are no UTF-8 is listed, and is no path of the file it names. The shell makes it, and takes it away again.
        await Shell(folder, """: > "$(printf 'x_\377.png')" """);
        try
        {
            await Refused(await MediaLibrary.ImportAsync(folder, _hasher), "x_\uFFFD.png" + again, _hasher);
        }
        finally
        {
            await Shell(folder, "rm x_*.png");
        }
    }

    private static async Task Shell(string folder, string line)
    {
        using var shell = Process.Start(new ProcessStartInfo("sh") { ArgumentList = { "-c", line }, WorkingDirectory = folder })!;
        await shell.WaitForExitAsync();
        Assert.Equal(0, shell.ExitCode);
    }

    /// <summary>Links in a set are the pictures they lead to: their sizes are the ones the list is held to, and the import's.</summary>
    [LinuxFact]
    public async Task ASetOfLinksIsTheSetTheyLeadTo()
    {
        var kept = _dir.CreateSubdirectory("kept").FullName;
        var pictures = _dir.CreateSubdirectory("set").CreateSubdirectory("p0001").CreateSubdirectory("4x4").FullName;
        long[] sizes = new long[2];
        for (var i = 0; i < 2; i++)
        {
            var name = string.Create(CultureInfo.InvariantCulture, $"s_{i:D5}.png");
            Picture("kept/" + name, width: 4 + i * 80);
            sizes[i] = new FileInfo(Path.Combine(kept, name)).Length;
            File.CreateSymbolicLink(Path.Combine(pictures, name), Path.Combine(kept, name));
        }
        await File.WriteAllTextAsync(At("set/patterns-export.json"), string.Create(CultureInfo.InvariantCulture, $$"""
            { "kind": "patterns lower thirds", "version": 1, "as": "sequence", "rate": "50",
              "files": { "p0001/4x4/s_00000.png": {{sizes[0]}}, "p0001/4x4/s_00001.png": {{sizes[1]}} } }
            """));
        var import = await MediaLibrary.ImportAsync(pictures, _hasher);
        Assert.True(import.Ok, import.Message);
        Assert.Equal(("50/1", sizes[0] + sizes[1]), (import.Info.FrameRate, import.SizeBytes));
    }

    /// <summary>A number wider than any name is long picks nothing, and costs nobody more than that.</summary>
    [Theory]
    [InlineData("s_%09999999999d.png")]
    [InlineData("s_%0256d.png")]
    public void ANumberWiderThanAnyNameIsNoSequence(string pattern)
    {
        var folder = Folder("s_00001.png");
        Assert.False(ImageSequence.IsSequenceLocation(Path.Combine(folder, pattern)));
        Assert.Empty(ImageSequence.Resolve(Path.Combine(folder, pattern)));
        Assert.True(ImageSequence.IsSequenceLocation(Path.Combine(folder, "s_%0255d.png")));
    }

    private sealed class Told(Action<ImportProgress> heard) : IProgress<ImportProgress>
    {
        public void Report(ImportProgress value) => heard(value);
    }
}
