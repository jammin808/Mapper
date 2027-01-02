using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using PlayMap.Core;
using PlayMap.Core.Bus;
using PlayMap.Core.Export;
using PlayMap.Core.Model;
using PlayMap.Core.Preflight;
using PlayMap.Engine.Export;
using PlayMap.Engine.Host;
using PlayMap.Engine.Optimise;
using PlayMap.Engine.Tests.Fleet;
using PlayMap.Engine.Tests.Packages;
using PlayMap.Engine.Tests.Rendering;
using PlayMap.Engine.Tests.Show;
using PlayMap.Engine.Tests.Spine;
using PlayMap.Media;
using PlayMap.Media.Export;

namespace PlayMap.Engine.Tests.Export;

/// <summary>EXPORT SHOW on a node: every run on every output in one folder that takes its place whole, the set before it untouched until then
/// however this one ends, and what is said of a set once the show has changed.</summary>
[Collection("render host")]
public sealed partial class ExportSetTests : IAsyncLifetime, IAsyncDisposable
{
    private const long Second = 1_000_000_000;
    private const string Line = "EXPORT SHOW pl_main";

    private readonly ExportShow _folder = new();
    private readonly HealthTests.Outputs _windows = new() { Now = [] };
    private readonly ConcurrentQueue<string> _steps = new();
    private readonly KeptFaults _log = new();
    private Action<string> _reached = static _ => { };
    private ExportOptions _options;
    private bool _supervised;
    private DateTime _written = new(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private long _free = 100_000_000_000;
    private IMediaBackend? _media;
    private ExportService? _service;
    private ExportExtension? _part;
    private ShowRig? _rig;

    public ExportSetTests()
    {
        Host.FfmpegFactAttribute.UseDefaultLibraries();
        _options = new()
        {
            Worker = WorkerLaunch.Dll(NodeExe.Locate()),
            Step = TimeSpan.FromMilliseconds(50),
            Supervised = () => _supervised,
            Free = _ => Interlocked.Read(ref _free),
            Reached = step =>
            {
                _steps.Enqueue(step);
                _reached(step);
            },
        };
    }

    private ShowRig Rig => _rig!;

    private string Exports => _folder.At(ExportService.FolderName);

    private string[] Folders => Directory.Exists(Exports) ? [.. Directory.EnumerateFileSystemEntries(Exports).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal)] : [];

    private ExportView View => _service!.View;

    private ExportSetView Set => Assert.Single(View.Sets);

    public Task InitializeAsync() => Task.CompletedTask;

    async Task IAsyncLifetime.DisposeAsync() => await DisposeAsync();

    public async ValueTask DisposeAsync()
    {
        await Stop();
        await TitlePackages.RemoveAsync(_folder.Folder.FullName);
    }

    private async Task Stop()
    {
        if (_part is not null)
            await _part.DisposeAsync();
        if (_rig is not null)
            await _rig.DisposeAsync();
        (_part, _rig) = (null, null);
    }

    /// <summary>Two runs of a second, the second a slide and then a sound, on two walls that show Main; a camera's wall, and one that is off.</summary>
    private static Project Show() => Project.CreateDefault("Tour") with
    {
        Id = "pj_tour",
        Settings = ProjectSettings.Default with { FrameRate = "25" },
        Media =
        [
            new MediaItem("md_voice", "Voice", MediaKind.Audio, "voice.wav", "", 0, MediaInfo.Unknown with { DurationNs = 600_000_000, AudioChannels = 2, AudioCodec = "pcm_s24le" }, []),
            new MediaItem("md_cam", "Camera 1", MediaKind.Stream, "srt://camera", "", 0, MediaInfo.Unknown, []),
        ],
        Generators = [new("gn_flat", "Flat", "pattern.flat", ParamSet.Empty.With("color", "#E02808"))],
        Playlists =
        [
            new Playlist("pl_main", "Main",
            [
                PlaylistItem.For("it_open", SourceRef.Generator("gn_flat"), "Opening: day 1") with { DurationNs = Second, End = EndAction.Hold },
                PlaylistItem.For("it_slide", SourceRef.Generator("gn_flat"), "Slide") with { DurationNs = 400_000_000 },
                PlaylistItem.For("it_voice", SourceRef.Media("md_voice"), "Voice") with { End = EndAction.Hold },
            ], false, null),
        ],
        Outputs =
        [
            HostRig.Screen("op_right", SourceRef.Playlist("pl_main"), 64, 48) with { Name = "Stage right" },
            HostRig.Screen("op_left", SourceRef.Playlist("pl_main"), 64, 48) with { Name = "Stage left" },
            HostRig.Screen("op_cam", SourceRef.Media("md_cam"), 64, 48) with { Name = "Camera wall" },
            HostRig.Screen("op_off", SourceRef.Generator("gn_flat"), 64, 48) with { Name = "Spare", Enabled = false },
        ],
    };

    private async Task Start(Project? show = null, bool saved = true, string? folder = null)
    {
        if (folder is null && !File.Exists(_folder.At("voice.wav")))
            _folder.Knock("voice.wav", 0.6, 0.1);
        _service = new ExportService(_log, _options);
        _part = new ExportExtension(_service);
        _rig = new ShowRig(show ?? Show(), s => _part.Configure(s with { Outputs = _windows, Media = _media ?? s.Media, ProjectFolder = saved ? folder ?? _folder.Folder.FullName : null }));
        await _part.StartAsync(_rig.Engine, CancellationToken.None);
    }

    private async Task<string> Asked(string line = Line)
    {
        var reply = await Rig.Run(line);
        Assert.True(reply is { Ok: true, Applied: false }, $"{line} → {reply.Payload}");
        using var doc = JsonDocument.Parse(reply.Payload!);
        return doc.RootElement.GetProperty("job").GetString()!;
    }

    private ExportJobView Job(string id) => View.Jobs.Single(j => j.Id == id);

    private async Task Until(Func<bool> condition, string what)
    {
        var waited = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(waited.Elapsed < TimeSpan.FromMinutes(3),
                $"{what} never came: {View.State} {View.Words}; {string.Join(" | ", View.Jobs.Select(j => $"{j.State} {j.Words}"))}; {string.Join(" | ", View.Sets.Select(s => $"{s.State} {s.Words}"))}");
            await Task.Delay(20);
        }
    }

    /// <summary>Asks for the set and waits for its end, the clock a minute on so that no two are of one time. Answers its folder's name.</summary>
    private async Task<string> Made(string line = Line)
    {
        Rig.Advance(60_000);
        var id = await Asked(line);
        await Until(() => ExportStates.IsOver(Job(id).State), "the set's end");
        Assert.True(Job(id).State == ExportStates.Done, Job(id).Words);
        await _service!.LookAsync(false, CancellationToken.None);
        return Path.GetFileName(Job(id).File);
    }

    private async Task<string> Failed()
    {
        Rig.Advance(60_000);
        var id = await Asked();
        await Until(() => ExportStates.IsOver(Job(id).State), "the set's end");
        Assert.Equal(ExportStates.Failed, Job(id).State);
        return Job(id).Words;
    }

    /// <summary>The set of a folder is whole: each file of its list there, as long and with the hash the list says.</summary>
    private static ExportSet Whole(string folder)
    {
        var set = ExportSet.Read(folder);
        Assert.NotNull(set);
        foreach (var file in set.Files)
        {
            var bytes = File.ReadAllBytes(Path.Combine(folder, file.Name));
            Assert.Equal((file.Size, file.Sha256), (bytes.LongLength, "sha256:" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes))));
        }
        return set;
    }

    /// <summary>Writes a file over, at a time no other writing of it has. A file is known by its size and time, and two writings within one tick of the
    /// file system's clock, which is up to 16 ms on Windows, have the same: the second would count as the first.</summary>
    private async Task Rewrite(string path, byte[] bytes)
    {
        await File.WriteAllBytesAsync(path, bytes);
        _written += TimeSpan.FromSeconds(2);
        File.SetLastWriteTimeUtc(path, _written);
    }

    private async Task<PreflightRow> Preflight(PreflightDepth depth = PreflightDepth.Quick) =>
        Assert.Single(await Rig.Engine.Services.PreflightChecks.Single(c => c.Section == "export").RunAsync(new PreflightContext(Rig.Engine, depth, false), CancellationToken.None));

    private JsonElement? Light() =>
        Rig.Context().GetProperty("items").EnumerateArray().Where(i => i.GetProperty("id").GetString() == "export").Select(i => (JsonElement?)i).FirstOrDefault();

    [Host.FfmpegFact]
    public async Task ASetIsEveryRunOnEveryOutputInOneFolderWithItsList()
    {
        await Start();
        var reply = await Rig.Run(Line);
        Assert.Equal("making the backup files of Main: 2 runs on 2 outputs, 4 files, 2 s — Spare: it is off; Camera wall: all it shows is left out: Camera 1 is live; Stage left, Stage right: Voice has no picture", reply.Effect);
        await Until(() => ExportStates.IsOver(Assert.Single(View.Jobs).State), "its end");
        var job = View.Jobs[0];
        Assert.True(job.State == ExportStates.Done, job.Words);
        var name = Assert.Single(Folders);
        Assert.Matches(@"^Tour-Main-\d{8}-\d{6}$", name);
        Assert.Equal(("backup files of Main", $"exports/{name}", 4, 4, 50L, 50L), (job.Name, job.File, job.Files, job.Made, job.Frames, job.Of));
        Assert.Equal($"exports/{name}, 4 files; not in them: Spare: it is off; Camera wall: all it shows is left out: Camera 1 is live; Stage left, Stage right: Voice has no picture", job.Words);

        var place = Path.Combine(Exports, name);
        string[] files = ["01-Opening--day-1-Stage-left.mp4", "01-Opening--day-1-Stage-right.mp4", "02-Slide-Stage-left.mp4", "02-Slide-Stage-right.mp4"];
        Assert.Equal([.. files, "READ ME FIRST.txt", "set.json"], Directory.EnumerateFileSystemEntries(place).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal));
        var set = Whole(place);
        Assert.Equal(files, set.Files.Select(f => f.Name));
        Assert.All(set.Files, f => Assert.Equal((25L, 25), (f.Frames, PictureTimes.Of(Path.Combine(place, f.Name)).Length)));
        // Its sound is in the first output's files alone, or every player would sound at once.
        Assert.Equal(["02-Slide-Stage-left.mp4"], set.Files.Where(f => f.Sound).Select(f => f.Name));
        Assert.InRange(Assert.Single(ExportShow.Knocks(Path.Combine(place, "02-Slide-Stage-left.mp4"))), 0.48, 0.52);
        Assert.Equal(("av1", "25", "Tour", "pl_main", "Main", name, 120.0), (set.Format, set.Rate, set.ShowName, set.Playlist, set.PlaylistName, set.Folder, set.UntilToldSeconds));
        Assert.Equal([(1, "it_open", "holds", 1.0), (2, "it_slide", "holds", 1.0)], set.Runs.Select(r => (r.Number, r.From, r.Ends, r.Seconds)));
        Assert.Equal([("Spare", ""), ("Camera wall", ""), ("Stage left", "2"), ("Stage right", "2")], set.Without.Where(n => n.Out).Select(n => (n.OutputName, string.Join(' ', n.Runs))));
        Assert.Equal([("md_voice", "voice.wav")], set.Inputs.Select(i => (i.Id, i.Name)));
        Assert.NotEqual("", set.Renderer);
        Assert.Equal(BuildInfo.Current.Version, set.PlayMap);

        // The sheet beside them names every file and no other, in the judge's own words, and has a mark that says how it is written.
        var bytes = await File.ReadAllBytesAsync(Path.Combine(place, ExportSheet.FileName));
        Assert.Equal([0xEF, 0xBB, 0xBF], bytes[..3]);
        var sheet = System.Text.Encoding.UTF8.GetString(bytes);
        Assert.Equal(files, Regex.Matches(sheet, @"\S+\.mp4(?=\s)").Select(m => m.Value).Order(StringComparer.Ordinal));
        var said = Regex.Replace(sheet, @"\s+", " ");
        foreach (var words in new[]
        {
            "- Spare: it is off", "- Camera wall: all it shows is left out: Camera 1 is live", "- Stage left, Stage right, cue 2: Voice has no picture", "Only Stage left has the sound",
            "Stage left 64 x 48, planned, on no display yet", "CUE 1 Opening: day 1 (0:01) F1 holds its last picture", "2. STOP PLAYMAP HERE", "a. Close PlayMap. b.",
        })
            Assert.Contains(words, said, StringComparison.Ordinal);
        Assert.All(set.NotInFiles, words => Assert.Contains(words, said, StringComparison.Ordinal));

        await Until(() => View.Sets.Length == 1, "the set seen");
        Assert.Equal(("current", $"exports/{name}", 4, 2, Line), (Set.State, Set.Folder, Set.Files, Set.Outputs, Set.Line));
        Assert.Matches("^current, made (\\d{4}-\\d\\d-\\d\\d )?\\d\\d:\\d\\d, 2 outputs, 4 files$", Set.Words);
        var row = await Preflight();
        Assert.Equal((Core.Bus.Light.Green, "Main", ""), (row.Light, row.Item, row.Fix));
        Assert.Contains("is not seen from here", row.Note, StringComparison.Ordinal);
        Assert.Null(Light());

        // Nothing written or said names a place on this machine.
        var here = _folder.Folder.FullName;
        Assert.DoesNotContain(here, File.ReadAllText(Path.Combine(place, "set.json")) + sheet + Rig.State().GetRawText() + Rig.Context().GetRawText() + row.Note, StringComparison.Ordinal);
        Assert.DoesNotContain(Rig.Engine.Journal.Recent(200), r => r.Text.Contains(here, StringComparison.Ordinal));
    }

    /// <summary>On a machine whose supervisor starts PlayMap again, the sheet has it held first and let go last; and it names each screen by the
    /// display its picture was on when the set landed.</summary>
    [Host.FfmpegFact]
    public async Task TheSheetIsOfTheMachineItWasMadeOn()
    {
        _supervised = true;
        _windows.Screens = [new DisplayInfo("DELL", "DELL", 0, 0, 1920, 1200, 60, true), new DisplayInfo(@"\\.\DISPLAY2", @"\\.\DISPLAY2", 1920, 0, 64, 48, 60, false)];
        _windows.Now = [new OutputHealth("op_left", true, 25, 0, 1, @"\\.\DISPLAY2")];
        var show = Show();
        await Start(show with { Outputs = [show.Outputs[0] with { Kind = OutputKind.Display, DisplayKey = @"\\.\DISPLAY7" }, show.Outputs[1] with { Kind = OutputKind.Display, DisplayKey = "2" }, .. show.Outputs[2..]] });
        var sheet = Regex.Replace(await File.ReadAllTextAsync(Path.Combine(Exports, await Made(), ExportSheet.FileName)), @"\s+", " ");
        Assert.Contains("Stage left 64 x 48, DISPLAY2, right of the main display (at 1920, 0) Stage right 64 x 48, DISPLAY7, which was not connected when these were made", sheet, StringComparison.Ordinal);
        Assert.True(sheet.IndexOf("PlayMap.Supervisor.exe\" stop", StringComparison.Ordinal) is > 0 and var stop && sheet.IndexOf("PlayMap.Supervisor.exe\" resume", StringComparison.Ordinal) > stop, sheet);
    }

    /// <summary>One thing at a time: what is only a name leaves the set current, and all else says which kind of thing it was.</summary>
    [Host.FfmpegFact]
    public async Task WhatWasChangedSinceIsSaid()
    {
        await Start();
        await Made();
        async Task Says(string state, string words, string edit)
        {
            await Rig.Ok(edit);
            await _service!.LookAsync(false, CancellationToken.None);
            Assert.True(Set.State == state && Set.Words.StartsWith(words, StringComparison.Ordinal), $"{edit}: {Set.State}: {Set.Words}");
        }
        await Says("current", "current, made", "SET op_left name \"Left wall\"");
        await Says("current", "current, made", "SET it_open label \"First\"");
        await Says("stale", "stale: the calibration changed since it was made", "SET op_left rotation 90");
        var row = await Preflight();
        Assert.Equal((Core.Bus.Light.Amber, "stale", Line), (row.Light, row.Value, row.Fix));
        Assert.Equal(("amber", $"backup files of Main: {Set.Words}"), (Light()!.Value.GetProperty("light").GetString(), Light()!.Value.GetProperty("state").GetString()));
        await Says("current", "current, made", "SET op_left rotation 0");
        await Says("stale", "stale: the show changed since it was made", "SET gn_flat params.values.color \"#00FF00\"");
        await Says("stale", "stale: the calibration and the show changed since it was made", "SET op_left blend.edges.left 4");
        await Says("stale", "stale: the calibration changed since it was made", "SET gn_flat params.values.color \"#E02808\"");
        await Says("current", "current, made", "SET op_left blend.edges.left 0");
    }

    /// <summary>A look reads no byte: it says what it does not know, and only a full preflight reads the file.</summary>
    [Host.FfmpegFact]
    public async Task AFileWrittenSinceIsNotKnownUntilItIsRead()
    {
        await Start();
        await Made();
        async Task Looked(PreflightDepth depth, Light light, string state, string words)
        {
            var row = await Preflight(depth);
            Assert.True(row.Light == light && row.Value == state && row.Note.StartsWith("backup files of Main: " + words, StringComparison.Ordinal), $"{depth}: {row.Light} {row.Value} {row.Note}");
        }
        var voice = _folder.At("voice.wav");
        var bytes = await File.ReadAllBytesAsync(voice);
        await Rewrite(voice, bytes);
        await Looked(PreflightDepth.Quick, Core.Bus.Light.Amber, "unknown", "not known to be current: voice.wav was written since and not read yet.");
        // One that does not wait for the reading says that it goes on.
        var hasty = Assert.Single(await new ExportPreflight { FullWait = TimeSpan.Zero }.RunAsync(new PreflightContext(Rig.Engine, PreflightDepth.Full, false), CancellationToken.None));
        Assert.Equal((Core.Bus.Light.Amber, "unknown"), (hasty.Light, hasty.Value));
        Assert.Contains("They are still being read: run it again in a while.", hasty.Note, StringComparison.Ordinal);
        await Looked(PreflightDepth.Full, Core.Bus.Light.Green, "current", "current, made");
        bytes[^1] ^= 1;
        await Rewrite(voice, bytes);
        await Looked(PreflightDepth.Quick, Core.Bus.Light.Amber, "unknown", "not known");
        await Looked(PreflightDepth.Full, Core.Bus.Light.Amber, "stale", "stale: the media changed since it was made (voice.wav)");
        File.Delete(voice);
        await Looked(PreflightDepth.Quick, Core.Bus.Light.Amber, "unknown", "not known to be current: voice.wav is not on this machine");
        bytes[^1] ^= 1;
        await Rewrite(voice, bytes);
        await Looked(PreflightDepth.Full, Core.Bus.Light.Green, "current", "current, made");

        // Its own files: another of the same length, then one that is not there.
        var file = Path.Combine(Exports, Assert.Single(Folders), "01-Opening--day-1-Stage-left.mp4");
        bytes = await File.ReadAllBytesAsync(file);
        bytes[^1] ^= 1;
        await Rewrite(file, bytes);
        await Looked(PreflightDepth.Full, Core.Bus.Light.Amber, "changed", "1 of 4 files is not the one it was made with");
        File.Delete(file);
        await Looked(PreflightDepth.Quick, Core.Bus.Light.Amber, "missing", "1 of 4 files is missing");
        Directory.Delete(Path.GetDirectoryName(file)!, recursive: true);
        await Looked(PreflightDepth.Quick, Core.Bus.Light.Amber, "missing", "4 of 4 files are missing");
    }

    /// <summary>What a node killed at each step leaves on the disk: a node that starts on it finds one set whole, and no part of another.</summary>
    [Host.FfmpegFact]
    public async Task ANodeKilledAtAnyStepLeavesAWholeSet()
    {
        await Start();
        var first = await Made();
        string Left(string step) => _folder.At("left " + step);
        _reached = step => Copy(_folder.Folder.FullName, Left(step));
        var second = await Made();
        _reached = static _ => { };
        Assert.Equal([second], Folders);
        await Stop();

        foreach (var (step, there, said) in new[]
        {
            ("read", new[] { first }, first), ("run 1", [first], first), ("run 2", [first], first), ("written", [first], first),
            ("landed", [first, second], second), ("replaced", [second], second),
        })
        {
            var exports = Path.Combine(Left(step), ExportService.FolderName);
            Assert.Equal(step is "run 1" or "run 2" or "written" ? 1 : 0, Directory.GetDirectories(exports, "*.part").Length);
            await Start(folder: Left(step));
            await Until(() => View.Sets.Length > 0 && Directory.GetDirectories(exports, "*.part").Length == 0, "the leftover's end after " + step);
            Assert.Equal(there, Directory.GetDirectories(exports).Select(Path.GetFileName).Order(StringComparer.Ordinal));
            Assert.All(there, name => Whole(Path.Combine(exports, name)));
            Assert.Equal((step, "exports/" + said), (step, Set.Folder));
            await Stop();
        }

        static void Copy(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (var file in Directory.GetFiles(from))
                File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
            foreach (var folder in Directory.GetDirectories(from).Where(d => !Path.GetFileName(d).StartsWith("left ", StringComparison.Ordinal)))
                Copy(folder, Path.Combine(to, Path.GetFileName(folder)));
        }
    }

    /// <summary>However the next one ends, the set there is stays as it is and is what is spoken of.</summary>
    [Host.FfmpegFact]
    public async Task ASetThatIsNotMadeLeavesTheOneBefore()
    {
        await Start();
        var good = await Made();
        void Stands()
        {
            Assert.Equal([good], Folders);
            Whole(Path.Combine(Exports, good));
            Assert.Equal("exports/" + good, Set.Folder);
        }

        // The disk fills.
        _reached = step => Interlocked.Exchange(ref _free, step == "run 1" ? 5_100_000_000 : Interlocked.Read(ref _free));
        Assert.Equal("the disk has 5.1 GB left, and an export leaves it 10", await Failed());
        Interlocked.Exchange(ref _free, 100_000_000_000);
        Stands();

        // What it is drawn from is written while it is made.
        var bytes = await File.ReadAllBytesAsync(_folder.At("voice.wav"));
        _reached = step =>
        {
            if (step == "run 2")
                File.WriteAllBytes(_folder.At("voice.wav"), [.. bytes[..^1], (byte)(bytes[^1] ^ 1)]);
        };
        Assert.Equal("voice.wav was changed while its files were made", await Failed());
        await Rewrite(_folder.At("voice.wav"), bytes);
        Stands();

        // Its place is refused: something stands there each time it asks.
        var taken = "";
        _reached = step =>
        {
            if (step != "written")
                return;
            taken = ExportSet.Read(Directory.GetDirectories(Exports, "*.part").Single())!.Folder;
            Directory.CreateDirectory(Path.Combine(Exports, taken));
        };
        Assert.Equal("its finished folder could not be moved into the show's exports folder: something has it open. The set before it is as it was", await Failed());
        Directory.Delete(Path.Combine(Exports, taken));
        Stands();

        // It is cancelled between two runs.
        _reached = step =>
        {
            if (step == "run 1")
                _ = Rig.Run("EXPORT CANCEL");
        };
        Rig.Advance(60_000);
        var id = await Asked();
        await Until(() => ExportStates.IsOver(Job(id).State), "the cancel");
        Assert.Equal(ExportStates.Cancelled, Job(id).State);
        Stands();

        // And a clip that is gone is named before anything is drawn.
        _reached = static _ => { };
        File.Delete(_folder.At("voice.wav"));
        _steps.Clear();
        Assert.Equal("voice.wav is not on this machine, or could not be read", await Failed());
        Assert.Empty(_steps);
        Stands();
        Assert.Equal((Core.Bus.Light.Amber, Line), (Row("export.failed").Light, Row("export.failed").Fix));

        // A line of the log names no place on this machine; the fault it carries is the system's own.
        Assert.Contains(_log.Entries, e => e.Words.StartsWith("The set's folder could not take its name, try 1 of ", StringComparison.Ordinal) && e.Fault is IOException);
        Assert.DoesNotContain(_log.Entries, e => e.Words.Contains(_folder.Folder.FullName, StringComparison.Ordinal));

        PreflightRow Row(string id) => Rig.Engine.Services.PreflightChecks.Single(c => c.Section == "export")
            .RunAsync(new PreflightContext(Rig.Engine, PreflightDepth.Quick, false), CancellationToken.None).GetAwaiter().GetResult().First(r => r.Id.StartsWith(id, StringComparison.Ordinal));
    }

    /// <summary>An arming ends the work and keeps the runs that are whole: after it only the others are drawn.</summary>
    [Host.FfmpegFact]
    public async Task ArmingKeepsTheRunsThatAreMade()
    {
        await Start();
        var once = 0;
        _reached = step =>
        {
            if (step == "run 1" && Interlocked.Exchange(ref once, 1) == 0)
                Rig.Run("SHOW ARM").GetAwaiter().GetResult();
        };
        var id = await Asked();
        await Until(() => Job(id).State == ExportStates.Queued && Job(id).Made == 2, "the job in the queue again with its first run");
        Assert.Equal("waits: the show is armed", View.Words);
        Assert.Equal(25, Job(id).Frames);
        Assert.Null(_service!.Pid);
        await Rig.Refused(Line);
        await Rig.Ok("SHOW DISARM");
        await Until(() => ExportStates.IsOver(Job(id).State), "its end");
        Assert.True(Job(id).State == ExportStates.Done, Job(id).Words);
        Assert.Equal(["read", "drawn 1", "run 1", "drawn 2", "run 2", "written", "landed", "replaced"], _steps);
        Whole(Path.Combine(Exports, Assert.Single(Folders)));
    }

    /// <summary>A library of many gigabytes is read off every lane: the node answers meanwhile, and an arming or a cancel ends it where it is.</summary>
    [Fact]
    public async Task ReadingTheShowsFilesEndsWithAnArmingAndACancel()
    {
        SparseFile.Make(_folder.At("still.png"), 4L << 30);
        var show = Show();
        var list = show.Playlists[0];
        await Start(show with
        {
            Media = [.. show.Media, new MediaItem("md_still", "Still", MediaKind.Image, "still.png", "", 0, MediaInfo.Unknown, [])],
            Playlists = [list with { Items = [PlaylistItem.For("it_still", SourceRef.Media("md_still"), "Still") with { DurationNs = Second, End = EndAction.Hold }] }],
        });
        var id = await Asked();
        await Until(() => Job(id).Words == "reading the show's files: 1 of 1", "the reading");
        await Rig.Ok("SHOW ARM");
        await Until(() => Job(id).State == ExportStates.Queued, "its end by the arming");
        await Rig.Ok("SHOW DISARM");
        await Until(() => Job(id).State == ExportStates.Drawing, "the reading again");
        await Rig.Ok("EXPORT CANCEL " + id);
        Assert.Equal(ExportStates.Cancelled, Job(id).State);
        Assert.Empty(_steps);
        Assert.Empty(Folders);
    }

    /// <summary>What this node made for the playlist goes when the next is there; a person's own copy and files stay.</summary>
    [Host.FfmpegFact]
    public async Task OnlyWhatThisNodeMadeIsTakenAway()
    {
        await Start();
        var first = await Made();
        var copy = Path.Combine(Exports, "keep this one");
        Directory.CreateDirectory(copy);
        foreach (var file in Directory.GetFiles(Path.Combine(Exports, first)))
            File.Copy(file, Path.Combine(copy, Path.GetFileName(file)));
        await File.WriteAllTextAsync(Path.Combine(Exports, first, "notes.txt"), "a person's");
        var second = await Made("EXPORT SHOW main TO hap-q");
        Assert.Equal([first + ".old", second, "keep this one"], Folders);
        Assert.Equal(["notes.txt"], Directory.GetFiles(Path.Combine(Exports, first + ".old")).Select(Path.GetFileName));
        Whole(copy);
        Assert.Equal(("exports/" + second, "EXPORT SHOW pl_main TO hap-q"), (Set.Folder, Set.Line));
        Assert.All(Whole(Path.Combine(Exports, second)).Files, f => Assert.EndsWith(".mov", f.Name, StringComparison.Ordinal));
    }

    /// <summary>The names in a set.json are looked for and deleted, so one with a name elsewhere is no set at all.</summary>
    [Theory]
    [InlineData("\"name\": \"../../voice.wav\"")]
    [InlineData("\"name\": \"C:\\\\voice.wav\"")]
    [InlineData("\"name\": \"..\"")]
    [InlineData("\"name\": 5")]
    public async Task ASetThatNamesAFileElsewhereIsNone(string name)
    {
        await Start();
        var folder = Path.Combine(Exports, "Tour-Main-1");
        Directory.CreateDirectory(folder);
        var stamp = new Core.Export.ExportStamp("sha256:1", "sha256:2", "sha256:3");
        var set = new ExportSet(ExportSet.Current, "1.0", "GL", "Tour-Main-1", "pj_tour", "Tour", "pl_main", "Main", 1, "25", "av1", 120, [],
            [new ExportSetFile("one.mp4", "op_left", "Stage left", 1, 25, false, 5, "sha256:4", "")], [], [], [], stamp);
        var good = set.Json();
        var json = good.Replace("\"name\": \"one.mp4\"", name, StringComparison.Ordinal);
        Assert.NotEqual(good, json);
        await File.WriteAllTextAsync(Path.Combine(folder, "set.json"), json);
        await _service!.LookAsync(false, CancellationToken.None);
        Assert.Equal(("unreadable", ""), (Set.State, Set.Line));
        Assert.Equal(Core.Bus.Light.Amber, (await Preflight(PreflightDepth.Full)).Light);
        await File.WriteAllTextAsync(Path.Combine(folder, "set.json"), good);
        await _service.LookAsync(false, CancellationToken.None);
        Assert.Equal("missing", Set.State);
    }

    [Theory]
    [InlineData("pl_nine", "no playlist 'pl_nine'")]
    [InlineData("pl_main TO h264", "h264 files are not made on this node: TO hap-q or TO av1")]
    [InlineData("pl_main UNTIL-TOLD 0", "UNTIL-TOLD is more than 0 and at most 86400 seconds, not 0")]
    [InlineData("pl_main UNTIL-TOLD soon", "UNTIL-TOLD is more than 0 and at most 86400 seconds, not soon")]
    [InlineData("pl_side", "no output has a file of Side: Spare: it is off; Camera wall: all it shows is left out: Camera 1 is live; Stage left, Stage right: all it shows is left out: Main is not in this run: nobody can know where it would be")]
    public async Task ALineThatMakesNoSetIsRefusedWithItsReason(string line, string why)
    {
        var show = Show();
        await Start(show with { Playlists = [.. show.Playlists, new Playlist("pl_side", "Side", [PlaylistItem.For("it_s", SourceRef.Generator("gn_flat"), "S") with { DurationNs = Second }], false, null)] });
        Assert.Equal(why, await Rig.Refused("EXPORT SHOW " + line));
        Assert.Empty(View.Jobs);
    }

    [Theory]
    [InlineData("")]
    [InlineData("pl_main UNTIL-TOLD")]
    [InlineData("pl_main TO av1 TO av1")]
    [InlineData("pl_main INTO /home/x")]
    public async Task ALineOfAnotherShapeIsAnsweredWithItsOwn(string line)
    {
        await Start();
        Assert.StartsWith("syntax: EXPORT SHOW <playlist> [UNTIL-TOLD <seconds>]", await Rig.Refused("EXPORT SHOW " + line), StringComparison.Ordinal);
    }

    /// <summary>Every output that its kind of file is not made of is said at the press, not one after an hour's work.</summary>
    [Fact]
    public async Task WhatAv1CannotMakeIsSaidBeforeAnythingIsDrawn()
    {
        const string None = "this node's FFmpeg has no libsvtav1, which makes AV1 files: HAP Q needs none";
        var lacks = false;
        _options = _options with { NoAv1 = () => lacks ? None : "" };
        var show = Show();
        await Start(show with { Outputs = [show.Outputs[0] with { Width = 63 }, show.Outputs[1] with { Height = 49 }, .. show.Outputs[2..]] });
        const string Why = "Stage left: AV1 needs even sides, and this picture is 64 × 49: make it as HAP Q; Stage right: AV1 needs even sides, and this picture is 63 × 48: make it as HAP Q";
        Assert.Equal(Why, await Rig.Refused(Line));
        async Task<string[]> Checked()
        {
            using var check = JsonDocument.Parse(await Rig.Ok("EXPORT CHECK pl_main"));
            return [.. check.RootElement.GetProperty("set").GetProperty("formats").EnumerateArray().Select(f => $"{f.GetProperty("id").GetString()}: {f.GetProperty("refused").GetString()}")];
        }
        Assert.Equal(["hap-q: ", "av1: " + Why], await Checked());
        lacks = true;
        Assert.Equal(None, await Rig.Refused(Line));
        Assert.Equal(["hap-q: ", "av1: " + None], await Checked());
        Assert.Empty(View.Jobs);
    }

    [Fact]
    public async Task ASetIsMadeOfAShowThatIsSavedAndNotArmed()
    {
        await Start(saved: false);
        Assert.Equal("save the show first: its files go to the exports folder beside it", await Rig.Refused(Line));
        await Rig.Ok("SHOW ARM");
        await Rig.Refused(Line);
        Assert.Empty(View.Jobs);
        await Rig.Ok("SHOW DISARM");
        await Rig.Ok("BLIND ON");
        Assert.StartsWith("a file is made of the live show, not of a blind draft", await Rig.Refused(Line), StringComparison.Ordinal);
    }

    /// <summary>What waits for a person is as long as the line says while something moves on it, two minutes when it does not, and ten seconds where
    /// nothing moves at all.</summary>
    [Fact]
    public async Task AnItemUntilToldIsAsLongAsTheLineSays()
    {
        var show = Show();
        var list = show.Playlists[0];
        show = show with { Playlists = [list with { Items = [list.Items[0] with { DurationNs = 0, End = EndAction.Next }] }] };
        await Start(show);
        async Task<(double Check, double Asked, string Words)> Lengths(string line)
        {
            using var check = JsonDocument.Parse(await Rig.Ok("EXPORT CHECK pl_main"));
            var set = check.RootElement.GetProperty("set");
            Assert.Equal(Line, set.GetProperty("line").GetString());
            // The same cue as a reader needs it to say the length of any UNTIL-TOLD: it waits only where something moves.
            var cue = Assert.Single(set.GetProperty("cues").EnumerateArray());
            Assert.Equal((1, set.GetProperty("seconds").GetDouble(), set.GetProperty("seconds").GetDouble() > 10, 0.0),
                (cue.GetProperty("run").GetInt32(), cue.GetProperty("seconds").GetDouble(), cue.GetProperty("waits").GetBoolean(), cue.GetProperty("lead").GetDouble()));
            Assert.Equal(set.GetProperty("outputs").GetInt32(), cue.GetProperty("outputs").GetArrayLength());
            var plan = ExportReport.Set(Rig.Engine.Store.Project, Rig.Engine.Store.Project.Playlists[0], 120, new HashSet<string>());
            var reply = await Rig.Run(line);
            Assert.True(reply.Ok, reply.Payload);
            using var asked = JsonDocument.Parse(reply.Payload!);
            await Rig.Ok("EXPORT CANCEL");
            return (set.GetProperty("seconds").GetDouble(), asked.RootElement.GetProperty("seconds").GetDouble(), plan.Runs[0].Words);
        }
        var (check, asked, words) = await Lengths(Line + " UNTIL-TOLD 7");
        Assert.Equal((10, 10), (check, asked));
        Assert.Equal("Opening: day 1 plays until told and nothing on it moves: 10 s of it", words);
        await Stop();
        await Start(show with { Generators = [new("gn_flat", "Bars", "pattern.motion", ParamSet.Empty)] });
        (check, asked, words) = await Lengths(Line);
        Assert.Equal((120, 120), (check, asked));
        Assert.StartsWith("Opening: day 1 plays until told: 120 s of it, and a player that loops it jumps there", words, StringComparison.Ordinal);
        // Half a frame more is a frame more.
        Assert.Equal(7.52, (await Lengths(Line + " UNTIL-TOLD 7.5")).Asked);
    }
}
