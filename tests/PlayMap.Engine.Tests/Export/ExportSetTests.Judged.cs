using PlayMap.Core.Preflight;
using PlayMap.Engine.Export;

namespace PlayMap.Engine.Tests.Export;

/// <summary>What is said of a set that is there: never that it is current where that is not known, and of which show file, playlist and folder it is.</summary>
public sealed partial class ExportSetTests
{
    private async Task Look() => await _service!.LookAsync(false, CancellationToken.None);

    /// <summary>A copy that a machine or a person writes over with one of the same length is no file anybody has read.</summary>
    [Host.FfmpegFact]
    public async Task ASetsOwnFileWrittenSinceIsNotCalledCurrent()
    {
        await Start();
        var folder = Path.Combine(Exports, await Made());
        Assert.Equal("current", Set.State);
        byte[] was = [];
        async Task Rewrite(string name)
        {
            was = await File.ReadAllBytesAsync(Path.Combine(folder, name));
            await File.WriteAllBytesAsync(Path.Combine(folder, name), [.. was[..^1], (byte)(was[^1] ^ 1)]);
        }
        await Rewrite("01-Opening--day-1-Stage-left.mp4");
        await Look();
        Assert.Equal(("unknown", "1 of 4 files was written since and not read yet. A full preflight reads it"), (Set.State, Set.Words));
        var said = Rig.State().GetProperty("export").GetProperty("sets")[0];
        Assert.Equal(("unknown", Set.Words), (said.GetProperty("state").GetString(), said.GetProperty("words").GetString()));
        Assert.Equal((Core.Bus.Light.Amber, "unknown", Line), await Row(PreflightDepth.Quick));
        await Rewrite("02-Slide-Stage-right.mp4");
        await Look();
        Assert.Equal(("unknown", "2 of 4 files were written since and not read yet. A full preflight reads them"), (Set.State, Set.Words));
        Assert.Equal((Core.Bus.Light.Amber, "changed", Line), await Row(PreflightDepth.Full));
        Assert.Equal("2 of 4 files are not the ones it was made with", Set.Words);

        async Task<(Core.Bus.Light, string, string?)> Row(PreflightDepth depth)
        {
            var row = await Preflight(depth);
            return (row.Light, row.Value, row.Fix);
        }
    }

    /// <summary>A set whose list does not read any more is one row, with the playlist it was of and the line that makes it again.</summary>
    [Host.FfmpegFact]
    public async Task ASetsListThatDoesNotReadIsOneRowOfItsPlaylist()
    {
        await Start();
        var name = await Made();
        var list = Path.Combine(Exports, name, ExportSet.FileName);
        var good = await File.ReadAllTextAsync(list);
        foreach (var (what, body) in new[]
        {
            ("empty", ""), ("null", "null"), ("{}", "{}"), ("[]", "[]"), ("cut in half", good[..(good.Length / 2)]), ("version 2", good.Replace("\"version\": 1", "\"version\": 2", StringComparison.Ordinal)),
            ("version 2 of another show", good.Replace("\"version\": 1", "\"version\": 2", StringComparison.Ordinal).Replace("pj_tour", "pj_other", StringComparison.Ordinal)),
        })
        {
            Assert.NotEqual(good, body);
            await File.WriteAllTextAsync(list, body);
            await Look();
            Assert.Equal((what, "exports/" + name, "unreadable", "pl_main", "Main", Line), (what, Set.Folder, Set.State, Set.Playlist, Set.Name, Set.Line));
            // It is said so for as long as it is.
            await Look();
            Assert.Equal((what, "unreadable", Line), (what, Set.State, Set.Line));
            await File.WriteAllTextAsync(list, good);
            await Look();
            Assert.Equal((what, "current"), (what, Set.State));
        }
        File.Delete(list);
        await Look();
        Assert.Equal(("unreadable", "its set.json is missing", Line), (Set.State, Set.Words, Set.Line));
    }

    /// <summary>A person's copy is as old as what it is a copy of: the node's own is the one that is spoken of.</summary>
    [Host.FfmpegFact]
    public async Task TheNodesOwnSetIsSpokenOfBeforeACopyOfIt()
    {
        await Start();
        var own = await Made();
        foreach (var name in Enumerable.Range(0, 30).Select(i => $"{(i % 2 == 0 ? "A" : "Zed")} copy {i:00}"))
        {
            Directory.CreateDirectory(Path.Combine(Exports, name));
            File.Copy(Path.Combine(Exports, own, ExportSet.FileName), Path.Combine(Exports, name, ExportSet.FileName));
        }
        await Look();
        Assert.Equal(("exports/" + own, "current"), (Set.Folder, Set.State));
        Directory.Delete(Path.Combine(Exports, own), recursive: true);
        await Look();
        Assert.Equal("exports/A copy 00", Set.Folder);
    }

    /// <summary>What was only renamed is as it was in the files, and their sheet and their names say what it was called.</summary>
    [Host.FfmpegFact]
    public async Task ARenamedSetIsCurrentAndSaysItsOldNames()
    {
        await Start();
        await Made();
        await Rig.Ok("SET op_left name \"Downstage\"");
        await Rig.Ok("SET it_open label \"Welcome\"");
        await Look();
        Assert.Equal("current", Set.State);
        Assert.EndsWith("its sheet says Stage left, now Downstage; Opening: day 1, now Welcome", Set.Words, StringComparison.Ordinal);
        Assert.Contains("now Downstage", (await Preflight()).Note, StringComparison.Ordinal);
        // The sound is in the files of the first by name, and that is another now.
        await Rig.Ok("SET op_left name \"Upstage\"");
        await Look();
        Assert.Contains("its sound is in the files of Stage left; made now it would be in those of Stage right", Set.Words, StringComparison.Ordinal);
    }

    /// <summary>What a look cannot see is said where it says green.</summary>
    [Host.FfmpegFact]
    public async Task PreflightSaysWhatItGoesBy()
    {
        await Start();
        await Made();
        Assert.Contains("by their sizes and times", (await Preflight(PreflightDepth.Full)).Note, StringComparison.Ordinal);
    }
}
