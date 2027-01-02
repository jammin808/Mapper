using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using PlayMap.Core.Export;
using PlayMap.Core.Media.Optimise;
using PlayMap.Core.Model;
using PlayMap.Core.Preflight;
using PlayMap.Engine.Export;
using PlayMap.Engine.Tests.Show;

namespace PlayMap.Engine.Tests.Export;

/// <summary>What is said of a set that is there: never that it is current where that is not known, and of which show file, playlist and folder it is.</summary>
public sealed partial class ExportSetTests
{
    private static readonly string[] Steps = ["read", "drawn 1", "run 1", "drawn 2", "run 2", "written", "landed", "replaced"];

    private async Task Look() => await _service!.LookAsync(false, CancellationToken.None);

    /// <summary>A copy that a machine or a person writes over with one of the same length is no file anybody has read.</summary>
    [Host.FfmpegFact]
    public async Task ASetsOwnFileWrittenSinceIsNotCalledCurrent()
    {
        await Start();
        var folder = Path.Combine(Exports, await Made());
        Assert.Equal("current", Set.State);
        byte[] was = [];
        async Task Another(string name)
        {
            was = await File.ReadAllBytesAsync(Path.Combine(folder, name));
            await Rewrite(Path.Combine(folder, name), [.. was[..^1], (byte)(was[^1] ^ 1)]);
        }
        await Another("01-Opening--day-1-Stage-left.mp4");
        await Look();
        Assert.Equal(("unknown", "1 of 4 files was written since and not read yet. A full preflight reads it"), (Set.State, Set.Words));
        var said = Rig.State().GetProperty("export").GetProperty("sets")[0];
        Assert.Equal(("unknown", Set.Words), (said.GetProperty("state").GetString(), said.GetProperty("words").GetString()));
        Assert.Equal((Core.Bus.Light.Amber, "unknown", Line), await Row(PreflightDepth.Quick));
        await Another("02-Slide-Stage-right.mp4");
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

    /// <summary>Whatever ends a step of a set, foreseen or not, ends that job and nothing else: its words say so once, the next is made, and the set
    /// before it is there until another is.</summary>
    [Host.FfmpegFact]
    public async Task AFaultAtAnyStepEndsItsOwnJobAlone()
    {
        await Start();
        var good = await Made();
        foreach (var fault in Steps)
        {
            _log.Entries.Clear();
            var once = 0;
            _reached = step =>
            {
                if (step == fault && Interlocked.Exchange(ref once, 1) == 0)
                    throw new InvalidOperationException("nobody foresaw this");
            };
            Rig.Advance(60_000);
            var id = await Asked();
            await Until(() => ExportStates.IsOver(Job(id).State), "the end after a fault at " + fault);
            Assert.InRange(_log.Entries.Count(e => e.Level >= LogLevel.Warning), 1, 3);
            await Look();
            if (fault is "landed" or "replaced")
            {
                // From its place on it is made, whatever comes.
                Assert.Equal((fault, ExportStates.Done), (fault, Job(id).State));
                good = Path.GetFileName(Job(id).File);
            }
            else
            {
                Assert.Equal((fault, ExportStates.Failed, "something nobody foresaw ended it: the node's log says what"), (fault, Job(id).State, Job(id).Words));
            }
            Assert.Equal((fault, "current", "exports/" + good), (fault, Set.State, Set.Folder));
            Whole(Path.Combine(Exports, good));
            Assert.DoesNotContain(Folders, f => f.EndsWith(".part", StringComparison.Ordinal));
        }
        _reached = static _ => { };
        Assert.Equal([await Made()], Folders);
    }

    /// <summary>A show saved under another name is another show to the person who has both files: neither takes the other's set away, nor speaks of it.</summary>
    [Host.FfmpegFact]
    public async Task TwoShowFilesInOneFolderHaveASetEach()
    {
        await Start();
        await Rig.Ok("PROJECT SAVE " + _folder.At("Friday.playmap"));
        var friday = await Made();
        await Rig.Ok("PROJECT SAVE " + _folder.At("Saturday.playmap"));
        await Look();
        Assert.Empty(View.Sets);
        await Rig.Ok("SET op_left rotation 90");
        var saturday = await Made();
        Assert.Equal([friday, saturday], Folders);
        Assert.Equal(("current", "exports/" + saturday), (Set.State, Set.Folder));
        await Rig.Ok("PROJECT SAVE");
        await Rig.Ok("PROJECT OPEN " + _folder.At("Friday.playmap"));
        await Look();
        Assert.Equal(("current", "exports/" + friday), (Set.State, Set.Folder));

        // A file that is called something else now is still the show its set was made of, and so is one made before sets said whose they are.
        File.Move(_folder.At("Friday.playmap"), _folder.At("Late.playmap"));
        await Rig.Ok("PROJECT OPEN " + _folder.At("Late.playmap"));
        await Look();
        Assert.Equal(("current", "exports/" + friday), (Set.State, Set.Folder));
        var late = await Made();
        Assert.Equal([saturday, late], Folders);
        var list = Path.Combine(Exports, late, ExportSet.FileName);
        var bare = JsonNode.Parse(await File.ReadAllTextAsync(list))!.AsObject();
        bare.Remove("showFile");
        await File.WriteAllTextAsync(list, bare.ToJsonString());
        await Look();
        Assert.Equal(("current", "exports/" + late), (Set.State, Set.Folder));
    }

    /// <summary>A name that a picture has in it is part of the picture; any other is only a name.</summary>
    [Theory]
    [InlineData("pattern.testcard", true)]
    [InlineData("pattern.identify", true)]
    [InlineData("pattern.flat", false)]
    public void ANameThatIsDrawnCountsAsPicture(string kind, bool drawn)
    {
        var show = Show();
        var wall = Project.CreateDefault("One").Canvases[0];
        show = show with
        {
            Generators = [new("gn_flat", "Flat", kind, ParamSet.Empty)],
            Canvases = [wall with { Id = "cv_wall", Name = "Wall", Layers = [wall.Layers[0] with { Source = SourceRef.Generator("gn_flat") }] }],
            Playlists = [show.Playlists[0] with { Items = [show.Playlists[0].Items[0], show.Playlists[0].Items[0] with { Id = "it_wall", Source = SourceRef.Canvas("cv_wall") }] }],
        };
        var was = Of(show);
        Assert.Equal(drawn ? "the show" : "", was.Changed(Of(show with { Canvases = [show.Canvases[0] with { Name = "Back wall" }] })));
        Assert.Equal(drawn ? "the show" : "", was.Changed(Of(show with { Outputs = [show.Outputs[0] with { Name = "Left" }, .. show.Outputs[1..]] })));
        // One that has no file of the playlist is on none of its pictures.
        Assert.Equal("", was.Changed(Of(show with { Outputs = [.. show.Outputs[..2], show.Outputs[2] with { Name = "Camera" }, show.Outputs[3]] })));
        // The card without its line of who it is draws no name.
        var plain = show with { Generators = [show.Generators[0] with { Params = ParamSet.Empty.With("identity", "false") }] };
        Assert.Equal(kind == "pattern.identify" ? "the show" : "", Of(plain).Changed(Of(plain with { Canvases = [plain.Canvases[0] with { Name = "Back wall" }] })));

        static ExportStamp Of(Project p)
        {
            var plan = ExportReport.Set(p, p.Playlists[0], 120, new HashSet<string>());
            Assert.Equal("", plan.Refused);
            return ExportStamp.Of(p, plan.Used, [], plan.Judged);
        }
    }

    /// <summary>What is drawn of a clip is the file this node plays of it: another version, or another's bytes, is another picture.</summary>
    [Host.FfmpegFact]
    public async Task TheVersionThatPlaysIsWhatTheSetIsOf()
    {
        const string Kept = "sha256:kept";
        var source = _folder.Moving("clip.mp4", 0.4);
        var version = _folder.Hap("version.mov", 0.4);
        var recipe = Recipe.For("hap", EncodeQuality.Show);
        var clip = ExportShow.Clip("md_clip", "clip.mp4", 0.4) with { ContentHash = "sha256:clip" };
        clip = clip with
        {
            Versions = [new MediaVersion("mv_1", "hap", recipe.Canonical(), recipe.KeyFor(clip), Kept, new FileInfo(version).Length, clip.Info with { VideoCodec = "hap" }, new VersionQuality(40, 39, 3, 0), "e", "n", 1)],
        };
        var show = Show();
        show = show with
        {
            Media = [clip],
            Playlists = [show.Playlists[0] with { Items = [PlaylistItem.For("it_clip", SourceRef.Media("md_clip"), "Clip") with { End = EndAction.Hold }] }],
        };
        _media = new StoreOnly(Kept, version);
        await Start(show);
        await Made();
        Assert.Equal("current", Set.State);
        await Rig.Ok("MEDIA USE md_clip SOURCE");
        await Look();
        Assert.Equal(("stale", "stale: the media changed since it was made"), (Set.State, Regex.Replace(Set.Words, @" \(.*", "")));
        await Rig.Ok("MEDIA USE md_clip AUTO");
        await Look();
        Assert.Equal("current", Set.State);
        var bytes = await File.ReadAllBytesAsync(version);
        await Rewrite(version, bytes);
        await Look();
        Assert.Equal("unknown", Set.State);
        Assert.Equal("current", (await Preflight(PreflightDepth.Full)).Value);
        bytes[^1] ^= 1;
        await Rewrite(version, bytes);
        Assert.StartsWith("backup files of Main: stale: the media changed since it was made (clip.mp4", (await Preflight(PreflightDepth.Full)).Note, StringComparison.Ordinal);
        // The source is where its sound comes from: it counts as it did.
        bytes[^1] ^= 1;
        await Rewrite(version, bytes);
        Assert.Equal("current", (await Preflight(PreflightDepth.Full)).Value);
        bytes = await File.ReadAllBytesAsync(source);
        bytes[^1] ^= 1;
        await Rewrite(source, bytes);
        Assert.Equal("stale", (await Preflight(PreflightDepth.Full)).Value);
    }

    /// <summary>Armed, an edit costs the node nothing here: the set is said to be unknown once, and is judged when the show is not armed any more.</summary>
    [Host.FfmpegFact]
    public async Task AnEditWhileArmedIsJudgedOnceItIsNot()
    {
        await Start();
        await Made();
        await Rig.Ok("SHOW ARM");
        await Look();
        Assert.Equal("current", Set.State);
        await Rig.Ok("SET gn_flat params.values.color \"#00FF00\"");
        await Until(() => Set.State != "current", "the word of the edit");
        Assert.Equal(("unknown", "not known to be current: the show was edited while armed, and is looked at again once it is not"), (Set.State, Set.Words));
        // Another edit says nothing new, and holds nothing.
        using var hashes = new ExportHashes(null);
        var sets = new ExportSets(hashes, _log);
        await sets.StepAsync(Rig.Engine, true, true);
        for (var i = 0; i < 100; i++)
        {
            Rig.Engine.Store.Replace(Rig.Engine.Store.Project with { Name = "Tour" }, "an edit");
            var before = Allocations.Start();
            var step = sets.StepAsync(Rig.Engine, false, true);
            var took = Allocations.Since(before);
            // A few hundred bytes, and up to 8 KB more where a collection in the background ends here; a judgement takes some 400 KB.
            Assert.True(step.IsCompleted && (i < 3 || took < 16 * 1024), $"{took} bytes for an edit");
            await step;
        }
        // Who asks is told: one that was looked at since the edit is known to be another.
        Assert.Equal("stale", Assert.Single(sets.View).State);
        await Rig.Ok("SHOW DISARM");
        await Until(() => Set.State == "stale", "the judgement");
        Assert.StartsWith("stale: the show changed since it was made", Set.Words, StringComparison.Ordinal);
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

    /// <summary>Windows takes 259 characters for a whole path unless somebody told it otherwise: a set asks for no more than 130 of them beside its show.</summary>
    [Host.FfmpegFact]
    public async Task ASetsPathIsShortHoweverLongTheNamesAre()
    {
        var show = Show();
        var (words, runes) = (string.Concat(Enumerable.Repeat("Very long name ", 12)), string.Concat(Enumerable.Repeat("長い名前", 20)));
        await Start(show with
        {
            Name = words,
            Playlists = [show.Playlists[0] with { Name = runes, Items = [.. show.Playlists[0].Items.Select(i => i with { Label = words })] }],
            Outputs = [show.Outputs[0] with { Name = words }, show.Outputs[1] with { Name = words }, .. show.Outputs[2..]],
        });
        var id = await Asked();
        await Until(() => ExportStates.IsOver(Job(id).State), "the set's end");
        Assert.True(Job(id).State == ExportStates.Done, Job(id).Words);
        var set = Whole(_folder.At(Job(id).File));
        Assert.Equal(4, set.Files.Select(f => f.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(set.Files, f => Assert.InRange($"{Job(id).File}{".old"}/{f.Name}".Length, 1, 130));
        Assert.All(set.Files, f => Assert.StartsWith(f.Run == 1 ? "01-Very" : "02-Very", f.Name, StringComparison.Ordinal));
        Assert.Contains("長い名前", Job(id).File, StringComparison.Ordinal);
    }

    /// <summary>A second press while the first is made would make the same files twice.</summary>
    [Host.FfmpegFact]
    public async Task ASetThatIsBeingMadeIsNotAskedForAgain()
    {
        await Start();
        var words = new ConcurrentQueue<string>();
        _reached = step =>
        {
            if (step is "read" or "run 1")
                words.Enqueue(Rig.Refused(Line).GetAwaiter().GetResult());
        };
        var id = await Asked();
        await Until(() => ExportStates.IsOver(Job(id).State), "the set's end");
        Assert.Equal(
        [
            $"the backup files of Main are being made: 0 of 50 frames. EXPORT CANCEL {id} first, to make them of the show as it is now",
            $"the backup files of Main are being made: 25 of 50 frames. EXPORT CANCEL {id} first, to make them of the show as it is now",
        ], words);
        Assert.Single(View.Jobs);
        _reached = static _ => { };
        // One of another kind is another set of files, and once it is over the same line is a new one.
        await Asked(Line + " TO hap-q");
        id = await Asked();
        Assert.StartsWith("the backup files of Main are asked for already", await Rig.Refused(Line), StringComparison.Ordinal);
        await Rig.Ok("EXPORT CANCEL");
        await Asked();
    }

    /// <summary>A cancel is kept however near the end of a run it comes.</summary>
    [Host.FfmpegFact]
    public async Task ACancelIsKeptAsARunEnds()
    {
        await Start();
        var good = await Made();
        Task? cancelled = null;
        _reached = step =>
        {
            if (step == "drawn 1")
                cancelled = _service!.CancelAsync(null);
        };
        Rig.Advance(60_000);
        var id = await Asked();
        await Until(() => ExportStates.IsOver(Job(id).State), "the set's end");
        Assert.Equal((ExportStates.Cancelled, "cancelled"), (Job(id).State, Job(id).Words));
        await cancelled!;
        Assert.Equal([good], Folders);
    }

    /// <summary>A show drawn from no file has a job with words from its first moment.</summary>
    [Host.FfmpegFact]
    public async Task WhatIsBeingMadeAlwaysHasWords()
    {
        var show = Show();
        await Start(show with { Playlists = [show.Playlists[0] with { Items = [show.Playlists[0].Items[0]] }] });
        var said = "";
        _reached = step => said = step == "read" ? Rig.Run("EXPORT JOBS").GetAwaiter().GetResult().Effect ?? "" : said;
        await Made();
        Assert.Matches("^1 export: .*[a-z]", said);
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
