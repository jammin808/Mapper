using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using PlayMap.Core.Media.Hap;
using PlayMap.Core.Model;
using PlayMap.Core.Preflight;
using PlayMap.Core.Storage;
using PlayMap.Core.Wire;
using PlayMap.Engine.Export;
using PlayMap.Engine.Host;
using PlayMap.Engine.Optimise;
using PlayMap.Engine.Tests.Fleet;
using PlayMap.Engine.Tests.Optimise;
using PlayMap.Engine.Tests.Packages;
using PlayMap.Engine.Tests.Rendering;
using PlayMap.Engine.Tests.Show;
using PlayMap.Engine.Tests.Spine;
using PlayMap.Media.Export;

namespace PlayMap.Engine.Tests.Export;

/// <summary>EXPORT OUTPUT on a node: the file at its name and nowhere else, the queue, what holds a frame back and what ends a job, and what
/// STATE, the context, preflight and the journal say of it. The worker is a real process; a job that has to be met on its way is an hour
/// long.</summary>
[Collection("render host")]
public sealed class ExportOutputTests : IAsyncLifetime, IAsyncDisposable
{
    private const long Second = 1_000_000_000;

    /// <summary>An hour of an output on which nothing moves: a worker met on its way.</summary>
    private const string Long = "EXPORT OUTPUT op_flat SECONDS 3600";

    private readonly ExportShow _folder = new();
    private readonly HealthTests.Outputs _windows = new() { Now = [] };
    private ExportOptions _options;
    private long _free = 100_000_000_000;
    private ExportService? _service;
    private ExportExtension? _part;
    private ShowRig? _rig;

    public ExportOutputTests()
    {
        Host.FfmpegFactAttribute.UseDefaultLibraries();
        _options = new() { Worker = WorkerLaunch.Dll(NodeExe.Locate()), Step = TimeSpan.FromMilliseconds(50), Free = _ => Interlocked.Read(ref _free) };
    }

    private ShowRig Rig => _rig!;

    private string Exports => _folder.At(ExportService.FolderName);

    private string[] Files => Directory.Exists(Exports) ? [.. Directory.EnumerateFileSystemEntries(Exports).Select(f => Path.GetFileName(f))] : [];

    private ExportView View => _service!.View;

    public Task InitializeAsync() => Task.CompletedTask;

    async Task IAsyncLifetime.DisposeAsync() => await DisposeAsync();

    public async ValueTask DisposeAsync()
    {
        if (_part is not null)
            await _part.DisposeAsync();
        if (_rig is not null)
            await _rig.DisposeAsync();
        await TitlePackages.RemoveAsync(_folder.Folder.FullName);
    }

    /// <summary>A flat output and one that plays Main: a second of flat, then a slide until told; a camera nothing shows.</summary>
    private static Project Show() => Project.CreateDefault("Show") with
    {
        Settings = ProjectSettings.Default with { FrameRate = "25" },
        Media = [new MediaItem("md_cam", "Camera 1", MediaKind.Stream, "srt://camera", "", 0, MediaInfo.Unknown, [])],
        Generators = [new("gn_flat", "Flat", "pattern.flat", ParamSet.Empty.With("color", "#E02808"))],
        Playlists =
        [
            new Playlist("pl_main", "Main",
            [
                PlaylistItem.For("it_open", SourceRef.Generator("gn_flat"), "Opening: day 1") with { DurationNs = Second, End = EndAction.Hold },
                PlaylistItem.For("it_slide", SourceRef.Generator("gn_flat"), "Slide"),
            ], false, null),
        ],
        Outputs =
        [
            HostRig.Screen("op_flat", SourceRef.Generator("gn_flat"), 64, 48) with { Name = "Flat wall" },
            HostRig.Screen("op_main", SourceRef.Playlist("pl_main"), 64, 48) with { Name = "Stage left" },
            HostRig.Screen("op_off", SourceRef.Generator("gn_flat"), 64, 48) with { Name = "Spare", Enabled = false },
        ],
    };

    private async Task Start(Project? show = null, bool saved = true, MediaBackend? media = null)
    {
        _service = new ExportService(NullLogger.Instance, _options);
        _part = new ExportExtension(_service);
        _rig = new ShowRig(show ?? Show(), s => _part.Configure(s with { Outputs = _windows, Media = media, ProjectFolder = saved ? _folder.Folder.FullName : null }));
        await _part.StartAsync(_rig.Engine, CancellationToken.None);
    }

    private async Task<string> Asked(string line)
    {
        var reply = await Rig.Run(line);
        Assert.True(reply.Ok, $"{line} → {reply.Payload}");
        Assert.False(reply.Applied);
        using var doc = JsonDocument.Parse(reply.Payload!);
        Assert.Equal("accepted", doc.RootElement.GetProperty("stage").GetString());
        return doc.RootElement.GetProperty("job").GetString()!;
    }

    private ExportJobView Job(string id) => View.Jobs.Single(j => j.Id == id);

    private async Task Until(Func<bool> condition, string what)
    {
        var waited = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(waited.Elapsed < TimeSpan.FromMinutes(3), $"{what} never came: {View.State} {View.Words}; {string.Join(" | ", View.Jobs.Select(j => $"{j.State} {j.Words}"))}");
            await Task.Delay(20);
        }
    }

    /// <summary>Waits for a job on its way, and answers its worker's process.</summary>
    private async Task<int> Drawing(string id)
    {
        var pid = 0;
        await Until(() =>
        {
            pid = _service!.Pid ?? 0;
            return pid != 0 && Job(id) is { State: ExportStates.Drawing, Frames: > 0 };
        }, "a frame of " + id);
        return pid;
    }

    private static bool Gone(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return p.HasExited;
        }
        catch (ArgumentException)
        {
            return true;
        }
    }

    private List<JournalRow> Rows() => [.. Rig.Engine.Journal.Recent(200).Where(r => r.Kind == "export")];

    [Host.FfmpegFact]
    public async Task ARunLandsUnderItsNameOnceItIsWhole()
    {
        await Start();
        var id = await Asked("EXPORT OUTPUT \"stage left\" PLAYLIST main FROM \"opening: day 1\" TO hap-q");
        await Until(() => Job(id).State == ExportStates.Done, "the file");

        var name = Assert.Single(Files);
        Assert.Matches(@"^Stage-left-Main-Opening--day-1-\d{8}-\d{6}\.mov$", name);
        Assert.Equal($"exports/{name}", Job(id).File);
        // A second of Opening, which holds, at the show's 25 a second.
        Assert.Equal((25L, 25L), (Job(id).Frames, Job(id).Of));
        Assert.Equal(25, PictureTimes.Of(Path.Combine(Exports, name)).Length);
        var recent = Rig.Engine.Journal.Recent(200).ToList();
        var verb = recent.FindIndex(r => r.Line?.StartsWith("EXPORT OUTPUT", StringComparison.Ordinal) == true);
        var done = recent.FindIndex(r => r.Kind == "export" && r.Text.Contains("done", StringComparison.Ordinal));
        Assert.True(verb >= 0 && done > verb, string.Join(" | ", recent.Select(r => r.Text)));
        Assert.DoesNotContain(Rig.Context().GetProperty("items").EnumerateArray(), i => i.GetProperty("id").GetString() == "export");
        // Asked again, the first file stays.
        id = await Asked("EXPORT OUTPUT op_main PLAYLIST pl_main FROM it_open");
        await Until(() => Job(id).State == ExportStates.Done, "the second file");
        Assert.Equal(2, Files.Length);
        await Fixture();
    }

    /// <summary>A slide of a second, then a sound file of two, its knock at half a second.</summary>
    private static Project Sounding(string location, long seconds = 2) => Show() with
    {
        Media = [new MediaItem("md_voice", "Voice", MediaKind.Audio, location, "", 0, MediaInfo.Unknown with { DurationNs = seconds * Second, AudioChannels = 2, AudioCodec = "pcm_s24le" }, [])],
        Playlists =
        [
            new Playlist("pl_main", "Main",
            [
                PlaylistItem.For("it_open", SourceRef.Generator("gn_flat"), "Opening") with { DurationNs = Second },
                PlaylistItem.For("it_voice", SourceRef.Media("md_voice"), "Voice") with { End = EndAction.Hold },
            ], false, null),
        ],
    };

    [Host.FfmpegFact]
    public async Task ARunsSoundIsInItsFileWhereTheAirHasIt()
    {
        _folder.Knock("voice.wav", 2, 0.5);
        await Start(Sounding("voice.wav"));
        var reply = await Rig.Run("EXPORT OUTPUT op_main PLAYLIST pl_main");
        Assert.Contains("3 s, 75 frames, with sound", reply.Effect, StringComparison.Ordinal);
        using var doc = JsonDocument.Parse(reply.Payload!);
        Assert.True(doc.RootElement.GetProperty("sound").GetBoolean());
        await Until(() => ExportStates.IsOver(Assert.Single(View.Jobs).State), "its end");
        Assert.True(View.Jobs[0] is { State: ExportStates.Done }, View.Jobs[0].Words);
        Assert.InRange(Assert.Single(ExportShow.Knocks(Path.Combine(Exports, Assert.Single(Files)))), 1.499, 1.501);
    }

    /// <summary>A sound that is not here ends its job by name; one that would fill the disk ends it before a byte of it.</summary>
    [Host.FfmpegFact]
    public async Task ARunWhoseSoundIsNotHereOrHasNoRoomEndsInWords()
    {
        await Start(Sounding("voice.wav", 7200));
        var id = await Asked("EXPORT OUTPUT op_main PLAYLIST pl_main");
        await Until(() => ExportStates.IsOver(Job(id).State), "its end");
        Assert.Equal((ExportStates.Failed, "voice.wav has no sound this node can read"), (Job(id).State, Job(id).Words));
        Assert.Empty(Files);

        Interlocked.Exchange(ref _free, 11_500_000_000);
        id = await Asked("EXPORT OUTPUT op_main PLAYLIST pl_main");
        await Until(() => ExportStates.IsOver(Job(id).State), "the second end");
        Assert.Equal("the disk has 11.5 GB left, its sound takes 2.1 while the file is made, and an export leaves it 10", Job(id).Words);
        Assert.Empty(Files);
    }

    /// <summary>A show made on another machine names its titles' folders there: the package on this one has the same pictures.</summary>
    [Host.FfmpegFact]
    public async Task ATitleOfAPackageIsReadWhereThisNodeHasIt()
    {
        var (home, stick) = (_folder.At("node"), TitlePackages.Make(_folder.At("stick")));
        TitlePackages.Stored(home, stick);
        var manifest = TitlePackages.Read(stick);
        await using var media = TitlePackages.Media(home);
        var waited = Stopwatch.StartNew();
        while (!media.Packages.IsRead)
        {
            Assert.True(waited.Elapsed < TimeSpan.FromMinutes(1), "the packages here were never read");
            await Task.Delay(20);
        }
        await Start(Show() with
        {
            Media = [new MediaItem("md_title", "Titles r3 p0001", MediaKind.ImageSequence, "/the/other/machine/" + manifest.Outputs[0].Folder, manifest.Identities()[0], 1,
                MediaInfo.Unknown with { Width = 64, Height = 36, FrameRate = "24/1" }, [])],
            Outputs = [HostRig.Screen("op_title", SourceRef.Media("md_title"), 64, 36)],
        }, media: media);

        var id = await Asked("EXPORT OUTPUT op_title SECONDS 0.2");
        await Until(() => ExportStates.IsOver(Job(id).State), "its end");
        Assert.True(Job(id) is { State: ExportStates.Done, Frames: 5 }, Job(id).Words);
    }

    /// <summary>A file system counts a name in bytes, 255 of them on Linux, and a letter here is three.</summary>
    [Host.FfmpegFact]
    public async Task ALongNameInAnotherScriptStillGivesTheFileAName()
    {
        var name = string.Concat(Enumerable.Repeat("映", 60));
        var show = Show();
        await Start(show with
        {
            Outputs = [show.Outputs[1] with { Name = name }],
            Playlists = [show.Playlists[0] with { Name = name, Items = [show.Playlists[0].Items[0] with { Label = name }] }],
        });
        var id = await Asked("EXPORT OUTPUT op_main PLAYLIST pl_main");
        await Until(() => ExportStates.IsOver(Job(id).State), "the end");
        Assert.Equal((ExportStates.Done, $"exports/{Assert.Single(Files)}"), (Job(id).State, Job(id).File));
        // The three share 68 letters.
        Assert.StartsWith($"{name[..22]}-{name[..23]}-{name[..23]}-", Files[0], StringComparison.Ordinal);
        Assert.InRange(System.Text.Encoding.UTF8.GetByteCount(Files[0]), 1, 255);
    }

    /// <summary>The folders a machine is searched in are no reader's business.</summary>
    [LinuxFact]
    public async Task ANodeWithoutFfmpegSaysSoAndNoneOfItsFolders()
    {
        _options = _options with { Worker = new WorkerLaunch("/usr/bin/env", ["-u", "PLAYMAP_FFMPEG_DIR", _options.Worker.FileName, .. _options.Worker.Prefix]) };
        await Start();
        var id = await Asked("EXPORT OUTPUT op_flat SECONDS 1");
        await Until(() => ExportStates.IsOver(Job(id).State), "the end");
        Assert.Equal((ExportStates.Failed, "this node has no FFmpeg 9 libraries that load"), (Job(id).State, Job(id).Words));
    }

    /// <summary>A line sent over and over fills the queue to its bound and no further.</summary>
    [Fact]
    public async Task TheQueueIsBounded()
    {
        await Start();
        await Rig.Ok("PLAYLIST GO pl_main it_slide");
        await Until(() => View.Words.Length == 0, "the start");
        for (var i = 0; i < ExportService.MostOpen; i++)
            await Asked(Long);
        Assert.Equal("50 exports are asked for already: EXPORT CANCEL takes one off", await Rig.Refused(Long));
        Assert.Equal(50, View.Jobs.Length);
        await Rig.Ok($"EXPORT CANCEL {View.Jobs[^1].Id}");
        await Asked(Long);
    }

    /// <summary>A GO starts its own playlist, on a node and in a file: another of its sync group stays idle.</summary>
    [Host.FfmpegFact]
    public async Task APlaylistOfTheSameSyncGroupIsAsIdleInTheFileAsOnTheAir()
    {
        static Playlist List(string id, string colour) => new(id, id, [PlaylistItem.For("it_" + id, SourceRef.Solid(colour), id) with { DurationNs = Second, End = EndAction.Hold }], false, "wall");
        static Layer Half(string list, int x) => new("ly_" + list, list, SourceRef.Playlist(list), new RectD(x, 0, 32, 48), 1, LayerBlend.Normal, true);
        var show = Show() with
        {
            Playlists = [List("left", "#E02020"), List("right", "#20E020")],
            Canvases = [new Canvas("cv_both", "Both", 64, 48, "#2020E0", [Half("left", 0), Half("right", 32)])],
            Outputs = [HostRig.Screen("op_both", SourceRef.Canvas("cv_both"), 64, 48), HostRig.Screen("op_right", SourceRef.Playlist("right"), 64, 48)],
        };
        await using var node = HostRig.Start(show);
        await node.Ok("PLAYLIST GO left");
        var air = await node.ReadUntil("op_both", p => HostRig.At(p, 64, 10, 24).R > 200);
        Assert.Equal((0, 0, 0), HostRig.At(air, 64, 50, 24));

        await Start(show);
        var id = await Asked("EXPORT OUTPUT op_both PLAYLIST left");
        await Until(() => Job(id).State == ExportStates.Done, "the file");
        var file = _folder.First(Path.Combine(Exports, Assert.Single(Files)));
        foreach (var x in new[] { 10, 50 })
        {
            var (r, g, b) = HostRig.At(file, 64, x, 24);
            var (ar, ag, ab) = HostRig.At(air, 64, x, 24);
            Assert.True(Math.Max(Math.Abs(r - ar), Math.Max(Math.Abs(g - ag), Math.Abs(b - ab))) <= 8, $"at {x} the file is {(r, g, b)}, the air {(ar, ag, ab)}");
        }
        Assert.Equal("op_right: all it shows is left out: right is not in this run: nobody can know where it would be", await Rig.Refused("EXPORT OUTPUT op_right PLAYLIST left"));
    }

    [Host.FfmpegFact]
    public async Task HeldAtAFrameWhileAPlaylistPlaysAndGoesOnAfterIt()
    {
        await Start();
        var id = await Asked(Long);
        await Drawing(id);
        // On no window at all: a playlist that plays is the show.
        await Rig.Ok("PLAYLIST GO pl_main it_slide");
        await Until(() => Job(id).State == ExportStates.Held, "the hold");
        Assert.Equal(("held", "waits: Main plays. Stop it, or export after the show"), (View.State, View.Words));
        var frame = Job(id).Frames;
        Assert.True(frame > 0);
        Assert.Equal(string.Create(CultureInfo.InvariantCulture, $"{frame} of 90000 frames"), Job(id).Words);
        await Task.Delay(500);
        Assert.Equal(frame, Job(id).Frames);

        await Rig.Ok("VIDEO STOP ON pl_main");
        await Until(() => View.Words == "waits: what people see stopped moving a moment ago", "the moment after");
        Assert.Equal(ExportStates.Held, Job(id).State);
        Rig.Advance(11_000);
        await Until(() => Job(id).State == ExportStates.Drawing && Job(id).Frames > frame, "the next frame");
        Assert.Equal([string.Create(CultureInfo.InvariantCulture, $"Flat wall held at frame {frame} — waits: Main plays. Stop it, or export after the show"),
            string.Create(CultureInfo.InvariantCulture, $"Flat wall goes on at frame {frame}")], Rows().Select(r => r.Text));
    }

    [Host.FfmpegFact]
    public async Task HeldWhileACameraIsInAWindowAndGoesOnInABlackout()
    {
        await Start();
        var id = await Asked(Long);
        await Drawing(id);
        // A camera on an output nobody sees holds nothing.
        await Rig.Ok("OUTPUT SOURCE op_main media:md_cam");
        await Task.Delay(500);
        Assert.Equal(ExportStates.Drawing, Job(id).State);
        _windows.Now = [new("op_main", true, 25, 0, 4, "DP-1")];
        await Until(() => Job(id).State == ExportStates.Held, "the hold");
        Assert.Equal("waits: Stage left shows a moving picture. Black out, or export after the show", View.Words);
        var frame = Job(id).Frames;

        await Rig.Ok("BLACKOUT ON");
        await Until(() => View.Words == "waits: what people see stopped moving a moment ago", "the blackout seen");
        Rig.Advance(11_000);
        await Until(() => Job(id).State == ExportStates.Drawing && Job(id).Frames > frame, "the next frame");
    }

    [Host.FfmpegFact]
    public async Task AFrameTheNodeDropsHoldsTheExportForAMinute()
    {
        _windows.Now = [new("op_flat", true, 25, 4, 4, "DP-1")];
        await Start();
        var id = await Asked(Long);
        await Drawing(id);
        _windows.Now = [new("op_flat", true, 25, 7, 4, "DP-1")];
        await Until(() => Job(id).State == ExportStates.Held, "the hold");
        Assert.Equal("paused for 60 s: 3 frames dropped while it ran", View.Words);
        Rig.Advance(59_000);
        await Task.Delay(500);
        Assert.Equal(ExportStates.Held, Job(id).State);
        Rig.Advance(2_000);
        await Until(() => Job(id).State == ExportStates.Drawing, "the next frame");
    }

    [Host.FfmpegFact]
    public async Task ArmingEndsTheWorkerAndItsJobStartsAgainOnceTheShowIsNotArmed()
    {
        await Start();
        var id = await Asked(Long);
        // An arming is no failure: after as many as end a job, a worker that dies is started again.
        for (var k = 0; k < ExportService.MostAttempts; k++)
        {
            var pid = await Drawing(id);
            await Rig.Ok("SHOW ARM");
            await Until(() => Job(id).State == ExportStates.Queued, "the job in the queue again");
            Assert.True(Gone(pid));
            Assert.Empty(Files);
            Assert.Equal("waits: the show is armed", View.Words);
            await Rig.Refused(Long);
            Assert.Single(View.Jobs);
            await Rig.Ok("SHOW DISARM");
        }
        var first = await Drawing(id);
        Assert.Contains(Rows(), r => r.Text == "Flat wall ended: the show is armed; it starts again once it is not");
        using (var worker = Process.GetProcessById(first))
            worker.Kill();
        await Until(() => _service!.Pid != first, "the worker's end seen");
        await Drawing(id);
        // A cancel is no change of the show: it runs while armed.
        await Rig.Ok("SHOW ARM");
        await Rig.Ok("EXPORT CANCEL " + id);
        Assert.Equal(ExportStates.Cancelled, Job(id).State);
    }

    [Host.FfmpegFact]
    public async Task ACancelledExportLeavesNothing()
    {
        await Start();
        var first = await Asked(Long);
        var second = await Asked("EXPORT OUTPUT op_main PLAYLIST pl_main FROM it_slide SECONDS 2");
        var pid = await Drawing(first);
        Assert.Equal(ExportStates.Queued, Job(second).State);
        Assert.Equal(first, View.Job!.Id);
        Assert.Single(Files);
        await Rig.Ok("EXPORT CANCEL " + second);
        Assert.Equal((ExportStates.Drawing, ExportStates.Cancelled), (Job(first).State, Job(second).State));

        var reply = await Rig.Run("EXPORT CANCEL");
        Assert.True(reply is { Ok: true, Applied: true, Effect: "cancelled Flat wall" }, reply.ToString());
        Assert.True(Gone(pid));
        Assert.Empty(Files);
        Assert.Equal(("idle", ExportStates.Cancelled), (View.State, Job(first).State));
        Assert.Equal("no export is asked for", await Rig.Refused("EXPORT CANCEL ALL"));
        Assert.Equal($"no export '{first}' is asked for or has failed", await Rig.Refused("EXPORT CANCEL " + first));
    }

    [Host.FfmpegFact]
    public async Task AWorkerThatDiesIsStartedAgainAndTheThirdTimeTheJobFails()
    {
        await Start();
        var id = await Asked(Long);
        for (var k = 0; k < ExportService.MostAttempts; k++)
        {
            var pid = await Drawing(id);
            using (var worker = Process.GetProcessById(pid))
                worker.Kill();
            await Until(() => _service!.Pid != pid, "the worker's end seen");
        }
        await Until(() => Job(id).State == ExportStates.Failed, "the failure");
        Assert.StartsWith("its worker ended without a word 3 times", Job(id).Words, StringComparison.Ordinal);
        Assert.Empty(Files);
        Assert.Contains(Rows(), r => !r.Ok && r.Text.StartsWith("Flat wall failed: its worker ended", StringComparison.Ordinal));

        JsonElement? Light() => Rig.Context().GetProperty("items").EnumerateArray().Where(i => i.GetProperty("id").GetString() == "export").Select(i => (JsonElement?)i).FirstOrDefault();
        Assert.Equal("red", Light()!.Value.GetProperty("light").GetString());
        var row = Assert.Single(await Preflight());
        Assert.Equal((Core.Bus.Light.Amber, "EXPORT OUTPUT op_flat SECONDS 3600"), (row.Light, row.Fix));

        await Rig.Ok("EXPORT CANCEL " + id);
        Assert.Null(Light());
        Assert.Empty(await Preflight());
    }

    private async Task<IReadOnlyList<PreflightRow>> Preflight() =>
        await Rig.Engine.Services.PreflightChecks.Single(c => c.Section == "export")
            .RunAsync(new PreflightContext(Rig.Engine, PreflightDepth.Quick, false), CancellationToken.None);

    /// <summary>A show on another machine's share: its room is asked of the folder, for it is on no drive of this one.</summary>
    [WindowsFact]
    public void AFolderOnAShareHasRoomToo()
    {
        var folder = _folder.Folder.FullName;
        var share = $@"\\localhost\{folder[0]}${folder[2..]}";
        Assert.True(Directory.Exists(share), share);
        Assert.InRange(new ExportOptions().Free(share), 1, new DriveInfo(folder).TotalSize);
    }

    [Host.FfmpegFact]
    public async Task ADiskThatFillsWhileItIsWrittenEndsTheExport()
    {
        await Start();
        var id = await Asked(Long);
        var pid = await Drawing(id);
        Interlocked.Exchange(ref _free, 5_100_000_000);
        await Until(() => Job(id).State == ExportStates.Failed, "the failure");
        Assert.Equal("the disk has 5.1 GB left, and an export leaves it 10", Job(id).Words);
        Assert.True(Gone(pid));
        Assert.Empty(Files);

        // Nor does one begin; and once there is room, the same line made clears the failure.
        id = await Asked("EXPORT OUTPUT op_flat SECONDS 1");
        await Until(() => Job(id).State == ExportStates.Failed, "the second failure");
        Assert.Empty(Files);
        Interlocked.Exchange(ref _free, ExportService.LeastFree + 1);
        id = await Asked("EXPORT OUTPUT op_flat SECONDS 1");
        await Until(() => Job(id).State == ExportStates.Done, "the file");
        Assert.Equal([Long], View.Failures.Select(j => j.Line));
    }

    [Host.FfmpegFact]
    public async Task WhatTheWorkerNamesFailsTheJobAtOnceWithoutThisMachinesFolders()
    {
        var show = Show();
        await Start(show with
        {
            Media = [ExportShow.Clip("md_gone", _folder.At("nowhere", "gone.mp4"), 3)],
            Outputs = [show.Outputs[0] with { Source = SourceRef.Media("md_gone") }],
        });
        var id = await Asked("EXPORT OUTPUT op_flat SECONDS 1");
        await Until(() => Job(id).State == ExportStates.Failed, "the failure");
        Assert.Contains("gone.mp4", Job(id).Words, StringComparison.Ordinal);
        Assert.DoesNotContain(_folder.Folder.FullName, Rig.Engine.State().Json + Rig.Engine.Context(), StringComparison.Ordinal);
        Assert.Empty(Files);
        Assert.Single(Rows());
    }

    [Host.FfmpegFact]
    public async Task WaitsForAVersionOfAClipToBeMade()
    {
        await using var rig = OptimiseRig.Start(options: OptimiseRig.HeldAtFirstFrame());
        var clip = await rig.ImportAsync(OptimiseClips.Mpeg4WithAudio(rig.Dir.FullName, 320, 180, 10), "Clip");
        await rig.Ok($"MEDIA OPTIMISE {clip} TO hap QUALITY FAST");
        await rig.Until(() => rig.Service.View.Running == 1, "the version's worker");

        await using var service = _service = new ExportService(NullLogger.Instance, _options);
        service.Attach(rig.Engine);
        var show = Show() with { Outputs = [Show().Outputs[0]] };
        var id = service.Add(new ExportAsk(ExportShow.Request(show, null) with { Starts = [] }, 25, "Flat wall", "EXPORT OUTPUT op_flat SECONDS 1", _folder.Folder.FullName, "Flat-wall")).Id!;
        service.Release(id);
        await Until(() => View.Words == "waits: a version of a clip is being made", "the wait");
        await Task.Delay(500);
        Assert.Equal((ExportStates.Queued, 0L), (Job(id).State, Job(id).Frames));
        await rig.Ok("MEDIA OPTIMISE CANCEL ALL");
        await Until(() => Job(id).State == ExportStates.Done, "the file");
    }

    [Host.FfmpegFact]
    public async Task TheNodesEndLeavesNoWorkerAndWhatAKilledNodeLeftGoes()
    {
        var node = EngineServices.ForTests().Settings.NodeId;
        foreach (var left in (string[])[$"ex00000001-{node}.part", "ex00000002-another.part", "exits"])
        {
            Directory.CreateDirectory(Path.Combine(Exports, left));
            await File.Create(Path.Combine(Exports, left, "picture.mov")).DisposeAsync();
        }
        await Start();
        await Until(() => Files.Length == 2, "the leftover's end");
        Assert.Equal(["ex00000002-another.part", "exits"], Files.Order(StringComparer.Ordinal));

        var pid = await Drawing(await Asked(Long));
        Assert.Equal(3, Files.Length);
        await _part!.DisposeAsync();
        _part = null;
        Assert.True(Gone(pid));
        Assert.Equal(2, Files.Length);
    }

    [Theory]
    [InlineData("op_flat TO h264", "h264 files are not made on this node: TO hap-q or TO av1")]
    [InlineData("op_flat TO /home/x.mov", "/home/x.mov files are not made on this node: TO hap-q or TO av1")]
    [InlineData("op_nine", "no output 'op_nine'")]
    [InlineData("op_off", "Spare: it is off")]
    [InlineData("op_flat SECONDS 0", "SECONDS is more than 0 and at most 86400, not 0")]
    [InlineData("op_flat SECONDS 86401", "SECONDS is more than 0 and at most 86400, not 86401")]
    [InlineData("op_flat PLAYLIST pl_main", "Flat wall: it does not show Main")]
    [InlineData("op_main PLAYLIST pl_nine", "no playlist 'pl_nine'")]
    [InlineData("op_main PLAYLIST pl_main FROM it_nine", "Main has no item 'it_nine'")]
    [InlineData("op_main", "Stage left: all it shows is left out: Main is a playlist: name it, PLAYLIST pl_main, and it is in the file")]
    public async Task ALineThatNamesNoFileIsRefusedWithItsReason(string line, string why)
    {
        await Start();
        Assert.Equal(why, await Rig.Refused("EXPORT OUTPUT " + line));
        Assert.Empty(View.Jobs);
    }

    /// <summary>The file by its other kind: its own ending, its own line, and the same journey.</summary>
    [Host.FfmpegFact]
    public async Task AnAv1FileLandsUnderItsNameInItsOwnKind()
    {
        await Start();
        var id = await Asked("EXPORT OUTPUT op_flat SECONDS 1 TO AV1");
        await Until(() => ExportStates.IsOver(Job(id).State), "its end");
        Assert.True(Job(id) is { State: ExportStates.Done, Frames: 25, Note: "" }, Job(id).ToString());
        Assert.Equal("EXPORT OUTPUT op_flat SECONDS 1 TO av1", Job(id).Line);
        var name = Assert.Single(Files);
        Assert.Matches(@"^Flat-wall-\d{8}-\d{6}\.mp4$", name);
        Assert.Equal(25, PictureTimes.Of(Path.Combine(Exports, name)).Length);
        var (r, g, b) = HostRig.At(ExportShow.Decoded(Path.Combine(Exports, name)).First(), 64, 32, 24);
        Assert.True(Math.Abs(r - 0xE0) < 6 && Math.Abs(g - 0x28) < 6 && Math.Abs(b - 0x08) < 6, $"{r} {g} {b}");
    }

    [Fact]
    public async Task AnAv1FileThatCannotBeMadeIsRefusedByNameBeforeAWorkerStarts()
    {
        const string Without = "this node's FFmpeg has no libsvtav1, which makes AV1 files: HAP Q needs none";
        var lacks = true;
        _options = _options with { NoAv1 = () => lacks ? Without : "" };
        var show = Show();
        await Start(show with { Outputs = [show.Outputs[0], HostRig.Screen("op_odd", SourceRef.Generator("gn_flat"), 63, 48) with { Name = "Narrow" }] });
        Assert.Equal(Without, await Rig.Refused("EXPORT OUTPUT op_flat TO av1"));
        lacks = false;
        Assert.Equal("Narrow: AV1 needs even sides, and this picture is 63 × 48: make it as HAP Q", await Rig.Refused("EXPORT OUTPUT op_odd TO av1"));
        Assert.Empty(View.Jobs);
    }

    [Theory]
    [InlineData("")]
    [InlineData("op_main FROM it_open")]
    [InlineData("op_flat SECONDS")]
    [InlineData("op_flat SECONDS 1 SECONDS 2")]
    [InlineData("op_flat INTO /home/x.mov")]
    public async Task ALineOfAnotherShapeIsAnsweredWithItsOwn(string line)
    {
        await Start();
        Assert.StartsWith("syntax: EXPORT OUTPUT <output>", await Rig.Refused("EXPORT OUTPUT " + line), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARunThatEndsByItselfTakesNoSecondsAndOneUntilToldThatMovesNeedsThem()
    {
        var show = Show();
        await Start(show with { Media = [ExportShow.Clip("md_clip", _folder.At("clip.mp4"), 3)], Outputs = [show.Outputs[1] with { Mode = OutputMode.Canvas, Source = SourceRef.Canvas("cv_1") }], Canvases = [Under(show)] });
        Assert.StartsWith("the run holds", await Rig.Refused("EXPORT OUTPUT op_main PLAYLIST pl_main SECONDS 5"), StringComparison.Ordinal);
        Assert.Equal("Slide plays until told: say SECONDS", await Rig.Refused("EXPORT OUTPUT op_main PLAYLIST pl_main FROM it_slide"));

        static Canvas Under(Project show) => new("cv_1", "Main canvas", 64, 48, "#000000",
        [
            new("ly_move", "Moves", SourceRef.Media("md_clip"), new(0, 0, 64, 48), 1, LayerBlend.Normal, true),
            new("ly_list", "List", SourceRef.Playlist(show.Playlists[0].Id), new(0, 0, 32, 24), 1, LayerBlend.Normal, true),
        ]);
    }

    [Fact]
    public async Task AShowThatIsNotSavedAndABlindDraftAreRefused()
    {
        await Start(saved: false);
        Assert.Equal("save the show first: its files go to the exports folder beside it", await Rig.Refused("EXPORT OUTPUT op_flat"));
        await Rig.Ok("BLIND ON");
        Assert.StartsWith("a file is made of the live show, not of a blind draft", await Rig.Refused("EXPORT OUTPUT op_flat"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACoreWithoutThePartSaysSo()
    {
        await using var rig = new ShowRig(Show());
        foreach (var line in (string[])["EXPORT OUTPUT op_flat", "EXPORT SHOW pl_main", "EXPORT JOBS", "EXPORT CANCEL"])
            Assert.Equal("exports are not made on this node", await rig.Refused(line));
        Assert.False(rig.State().TryGetProperty("export", out _));
    }

    /// <summary>STATE.export with two files made and an hour on its way, what moves between runs fixed.</summary>
    private async Task Fixture()
    {
        Assert.Equal(await Rig.Ok("EXPORT JOBS"), Rig.State().GetProperty("export").GetRawText());
        await Drawing(await Asked(Long));
        var export = JsonNode.Parse(Rig.State().GetProperty("export").GetRawText())!.AsObject();
        await Rig.Ok("EXPORT CANCEL");
        export["job"] = "ex00000001";
        var n = 0;
        foreach (var job in export["jobs"]!.AsArray().Select(j => j!.AsObject()).Prepend(export))
        {
            if (job != export)
                job["id"] = string.Create(CultureInfo.InvariantCulture, $"ex{++n:x8}");
            job["fps"] = 50;
            if (n > 1)
            {
                var file = string.Create(CultureInfo.InvariantCulture, $"exports/Stage-left-Main-Opening--day-1-20261222-19300{n}.mov");
                (job["file"], job["words"]) = (file, file);
                continue;
            }
            Assert.True(job["leftS"]!.GetValue<double>() > 0);
            (job["frames"], job["leftS"], job["words"]) = (4500, 1710, "4500 of 90000 frames");
        }
        // A set as ExportSetTests has them made, said of a show that was changed since.
        export["sets"]!.AsArray().Add(new JsonObject
        {
            ["folder"] = "exports/Day-1-Main-20261222-181500", ["playlist"] = "pl_main", ["name"] = "Main", ["state"] = "stale",
            ["words"] = "stale: the calibration changed since it was made", ["made"] = 1_798_049_700_000, ["files"] = 6, ["outputs"] = 2, ["line"] = "EXPORT SHOW pl_main",
        });
        var fixture = new JsonObject { ["export"] = export }.ToJsonString(FixtureJson.Indented) + "\n";
        var cards = JsonNode.Parse(Cards)!.ToJsonString(FixtureJson.Indented) + "\n";
        string At(string name) => Path.Combine(NodeExe.RepoRoot(), "tests", "fixtures", "state", name);
        if (Environment.GetEnvironmentVariable("PLAYMAP_WRITE_FIXTURES") == "1")
        {
            DurableFile.WriteAllText(At("export.json"), fixture);
            DurableFile.WriteAllText(At("export.cards.json"), cards);
        }
        Assert.Equal(DurableFile.ReadAllText(At("export.json")).ReplaceLineEndings("\n"), fixture);
        Assert.Equal(DurableFile.ReadAllText(At("export.cards.json")).ReplaceLineEndings("\n"), cards);
    }

    /// <summary>What the desk's generic card template renders for STATE.export: the export's card and a row per job.</summary>
    internal const string Cards = """
        [
          {
            "id": "export",
            "title": "Export",
            "path": "export",
            "light": { "path": "export.state", "amber": [ "waits", "held" ], "green": [ "drawing" ] },
            "words": "export.words",
            "fields": [
              { "label": "Export", "path": "export.name" },
              { "label": "State", "path": "export.state" },
              { "label": "Frames", "path": "export.frames" },
              { "label": "Of", "path": "export.of" },
              { "label": "fps", "path": "export.fps" },
              { "label": "Left s", "path": "export.leftS" }
            ],
            "actions": [ "EXPORT CANCEL ALL" ]
          },
          {
            "id": "export.job",
            "title": "Export job",
            "path": "export.jobs[]",
            "key": "id",
            "light": { "path": "state", "red": [ "failed" ], "amber": [ "queued", "held" ], "green": [ "drawing", "done" ] },
            "words": "words",
            "fields": [
              { "label": "Export", "path": "name" },
              { "label": "State", "path": "state" },
              { "label": "Frames", "path": "frames" },
              { "label": "Of", "path": "of" },
              { "label": "File", "path": "file" },
              { "label": "Files made", "path": "made" },
              { "label": "Of files", "path": "files" }
            ],
            "actions": [ "EXPORT CANCEL {id}" ]
          },
          {
            "id": "export.set",
            "title": "Backup files",
            "path": "export.sets[]",
            "key": "folder",
            "light": { "path": "state", "amber": [ "stale", "missing", "changed", "unknown", "unreadable" ], "green": [ "current" ] },
            "words": "words",
            "fields": [
              { "label": "Playlist", "path": "name" },
              { "label": "State", "path": "state" },
              { "label": "Files", "path": "files" },
              { "label": "Outputs", "path": "outputs" },
              { "label": "Folder", "path": "folder" }
            ],
            "actions": [ "EXPORT SHOW {playlist}" ]
          }
        ]
        """;
}
