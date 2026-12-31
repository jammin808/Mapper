using System.Diagnostics;
using System.Net.Sockets;
using PlayMap.Core.Content;
using PlayMap.Core.Export;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Engine.Export;
using PlayMap.Engine.Optimise;
using PlayMap.Engine.Tests.Packages;
using PlayMap.Engine.Tests.Rendering;
using PlayMap.Engine.Tests.Spine;
using PlayMap.Media.Export;
using PlayMap.Media.Ffmpeg;

namespace PlayMap.Engine.Tests.Export;

/// <summary>The export worker as the process it is (tools/PlayMap.Node export-worker): the frames of a request in the files beside it,
/// each once and in order, with no port opened and nothing written anywhere else; held, cancelled and left alone.</summary>
[Collection("render host")]
public sealed class ExportWorkerTests : IAsyncLifetime, IAsyncDisposable
{
    private const int Width = 320, Height = 180, Frames = 60;

    private readonly ExportShow _show = new();
    private readonly List<Process> _started = [];

    public Task InitializeAsync() => Task.CompletedTask;

    async Task IAsyncLifetime.DisposeAsync() => await DisposeAsync();

    /// <summary>The workers ended and the folder gone. Windows says a process has ended a moment before it lets go of its current folder,
    /// which is in there: the folder is asked for again until then, and one held for longer fails the test.</summary>
    public async ValueTask DisposeAsync()
    {
        foreach (var process in _started)
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
            process.Dispose();
        }
        _started.Clear();
        await TitlePackages.RemoveAsync(_show.Folder.FullName);
    }

    private string Job => _show.At("job");

    /// <summary>The frame code on one output, and one colour, more red than blue, on another.</summary>
    private static Project Coded() => Project.CreateDefault("Coded") with
    {
        Settings = ProjectSettings.Default with { FrameRate = "25" },
        Generators =
        [
            new("gn_code", "Code", FrameCode.KindId, ParamSet.Empty),
            new("gn_flat", "Flat", "pattern.flat", ParamSet.Empty.With("color", "#E02808")),
        ],
        Outputs =
        [
            HostRig.Screen("op_flat", SourceRef.Generator("gn_flat"), 64, 48),
            HostRig.Screen("op_code", SourceRef.Generator("gn_code"), Width, Height),
        ],
    };

    private string Asked(Project project, params string[] files) => Asked(ExportFormat.HapQ, project, files);

    private string Asked(ExportFormat format, Project project, params string[] files)
    {
        Directory.CreateDirectory(Job);
        var path = Path.Combine(Job, "request.json");
        new ExportJob(ExportShow.Request(project, null), Frames, [.. files]) { Format = format.Id }.Write(path);
        return path;
    }

    /// <summary>The worker with a home, a temporary folder and a current folder of its own, all empty.</summary>
    private Process Started(string request)
    {
        var info = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Directory.CreateDirectory(_show.At("cwd")).FullName,
        };
        foreach (var name in (string[])["HOME", "USERPROFILE", "TMPDIR", "TMP", "TEMP", "LOCALAPPDATA", "APPDATA", "XDG_CACHE_HOME", "XDG_CONFIG_HOME", "XDG_DATA_HOME", "XDG_RUNTIME_DIR"])
            info.Environment[name] = Directory.CreateDirectory(_show.At("away", name)).FullName;
        // What the runtime and the software GL keep for themselves is not the worker's writing.
        info.Environment["DOTNET_EnableDiagnostics"] = "0";
        info.Environment["MESA_SHADER_CACHE_DISABLE"] = "1";
        foreach (var word in (string[])[NodeExe.Locate(), ExportJob.Word, request])
            info.ArgumentList.Add(word);
        var process = Process.Start(info)!;
        _started.Add(process);
        return process;
    }

    private static async Task<WorkerEvent> Next(Process worker, string kind)
    {
        while (await worker.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(90)) is { } line)
            if (WorkerProtocol.Parse(line) is { } e && (e.Kind == kind || e.Kind is "failed"))
                return e.Kind == kind ? e : throw new InvalidOperationException("the worker failed: " + e.Words);
        throw new InvalidOperationException($"the worker ended with no {kind} line: {await worker.StandardError.ReadToEndAsync()}");
    }

    private static async Task<int> Ended(Process worker)
    {
        await worker.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(60));
        return worker.ExitCode;
    }

    /// <summary>A file as FFmpeg gives it, every picture as it is stored.</summary>
    private byte[] Raw(string file, string format)
    {
        var raw = _show.At(file + "." + format);
        using var p = Process.Start(new ProcessStartInfo(Clips.Ffmpeg(),
            $"-hide_banner -loglevel error -y -i \"{Path.Combine(Job, file)}\" -fps_mode passthrough -f rawvideo -pix_fmt {format} \"{raw}\"") { UseShellExecute = false })!;
        p.WaitForExit();
        Assert.Equal(0, p.ExitCode);
        return File.ReadAllBytes(raw);
    }

    [Host.FfmpegFact]
    public async Task EveryFrameIsInItsFileOnceAndInOrderAndNothingElseIsWrittenOrListenedOn()
    {
        var worker = Started(Asked(Coded(), "flat.mov", "code.mov"));
        await worker.StandardInput.WriteLineAsync(WorkerProtocol.Knobs(new WorkerKnobs("waiting", 1, 1, false)));
        var hello = await Next(worker, "hello");
        Assert.Equal(worker.Id, hello.Pid);
        var held = await Next(worker, "held");
        Assert.True(held is { On: true, Frames: 0 }, held.ToString());
        worker.Refresh();
        Assert.Equal(ProcessPriorityClass.BelowNormal, worker.PriorityClass);
        if (OperatingSystem.IsLinux())
        {
            using var heard = new UdpClient(0, AddressFamily.InterNetwork);
            Assert.NotEmpty(Sockets(Environment.ProcessId));
            Assert.Equal([], Sockets(worker.Id));
        }

        await worker.StandardInput.WriteLineAsync(WorkerProtocol.Knobs(new WorkerKnobs("run", 1, 1, false)));
        Assert.False((await Next(worker, "held")).On);
        foreach (var output in (string[])["op_flat", "op_code"])
        {
            var done = await Next(worker, "done");
            Assert.Equal((output, (long)Frames, ""), (done.Job, done.Frames, done.Note));
            Assert.True(done.Quality.PsnrMin > 30, done.ToString());
        }
        Assert.Equal(0, await Ended(worker));

        Assert.Equal(["code.mov", "flat.mov", "request.json"], Directory.EnumerateFileSystemEntries(Job).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal));
        foreach (var folder in (string[])["away", "cwd"])
            Assert.Equal([], Directory.EnumerateFiles(_show.At(folder), "*", SearchOption.AllDirectories));

        var grey = Raw("code.mov", "gray");
        Assert.Equal(Frames * Width * Height, grey.Length);
        var reader = new FrameCodeReader();
        for (var k = 0; k < Frames; k++)
        {
            var reading = reader.Read(grey.AsSpan(k * Width * Height, Width * Height), Width, Height);
            Assert.True(reading.Sightings.Length > 0, $"frame {k}: {FrameCodeReading.Words(reading.Reason)}");
            Assert.All(reading.Sightings, s => Assert.Equal(new FrameCodeFields(k, 0, 2, FrameCode.NodeTag(ExportShow.NodeId)), s.Fields));
        }
        Assert.Equal(Enumerable.Range(0, Frames).Select(k => ExportShow.Rate.TimeOf(k)), PictureTimes.Of(Path.Combine(Job, "code.mov")));

        var rgb = Raw("flat.mov", "rgb24");
        Assert.True(Math.Abs(rgb[0] - 0xE0) < 8 && rgb[2] < 20, $"{rgb[0]} {rgb[1]} {rgb[2]}");
    }

    /// <summary>The encoder holds pictures back as it looks ahead: none is lost by it, doubled or out of its place.</summary>
    [Host.FfmpegFact]
    public async Task EveryFrameOfAnAv1FileIsInItOnceAndInOrder()
    {
        var worker = Started(Asked(ExportFormat.Av1, Coded(), "flat.mp4", "code.mp4"));
        Assert.Equal("av1", (await Next(worker, "hello")).Encoder);
        foreach (var output in (string[])["op_flat", "op_code"])
        {
            var done = await Next(worker, "done");
            Assert.Equal((output, (long)Frames, ""), (done.Job, done.Frames, done.Note));
        }
        Assert.Equal(0, await Ended(worker));
        Assert.Equal(["code.mp4", "flat.mp4", "request.json"], Directory.EnumerateFileSystemEntries(Job).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal));
        foreach (var folder in (string[])["away", "cwd"])
            Assert.Equal([], Directory.EnumerateFiles(_show.At(folder), "*", SearchOption.AllDirectories));

        var reader = new FrameCodeReader();
        var k = 0;
        foreach (var picture in ExportShow.Decoded(Path.Combine(Job, "code.mp4")))
        {
            var reading = reader.Read([.. Enumerable.Range(0, Width * Height).Select(i => picture[i * 4 + 1])], Width, Height);
            Assert.True(reading.Sightings.Length > 0, $"frame {k}: {FrameCodeReading.Words(reading.Reason)}");
            Assert.All(reading.Sightings, s => Assert.Equal(new FrameCodeFields(k, 0, 2, FrameCode.NodeTag(ExportShow.NodeId)), s.Fields));
            k++;
        }
        Assert.Equal(Frames, k);
    }

    /// <summary>The run's sound goes into the first file alone, or every projector's player would sound; what it was made from is gone.</summary>
    [FfmpegTheory]
    [InlineData("hap-q")]
    [InlineData("av1")]
    public async Task TheSoundIsInTheFirstFileAndNothingOfItIsLeftBesideThem(string kind)
    {
        var format = ExportFormat.Find(kind)!;
        string[] files = ["flat" + format.Ending, "code" + format.Ending];
        var path = Asked(format, Coded(), files);
        var job = ExportJob.Read(path);
        (job with { Request = job.Request with { Sound = [new RunSound("md", _show.Knock("knock.wav", 2, 1), 0, 2_000_000_000, 0, 1, 1)] } }).Write(path);
        var worker = Started(path);
        await Next(worker, "hello");
        Assert.Equal(kind == "av1" ? "aac, 256 kbit/s" : "pcm_s24le copied", (await Next(worker, "done")).Audio);
        Assert.Equal("no audio", (await Next(worker, "done")).Audio);
        Assert.Equal(0, await Ended(worker));
        Assert.Equal([files[1], files[0], "request.json"], Directory.EnumerateFileSystemEntries(Job).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal));
        Assert.InRange(Assert.Single(ExportShow.Knocks(Path.Combine(Job, files[0]))), 0.98, 1.02);
        Assert.Throws<MediaOpenException>(() => ExportShow.Knocks(Path.Combine(Job, files[1])));
    }

    [Host.FfmpegFact]
    public async Task SoundThatCannotBeReadAndAJobThatIsCancelledLeaveNoneBehind()
    {
        var path = Asked(Coded(), "flat.mov", "code.mov");
        var job = ExportJob.Read(path);
        ExportJob Heard(string file, long seconds) => job with
        {
            Frames = seconds * 25,
            Request = job.Request with { Sound = [new RunSound("md", file, 0, seconds * 1_000_000_000, 0, 1, 1)] },
        };
        Heard(_show.At("nowhere", "gone.wav"), 2).Write(path);
        var worker = Started(path);
        Assert.EndsWith("the worker failed: gone.wav has no sound this node can read", (await Assert.ThrowsAsync<InvalidOperationException>(() => Next(worker, "done"))).Message, StringComparison.Ordinal);
        Assert.Equal(1, await Ended(worker));
        Assert.Equal(["request.json"], Directory.EnumerateFileSystemEntries(Job).Select(f => Path.GetFileName(f)));

        // One that cannot be written is named without this machine's folder.
        Directory.CreateDirectory(Path.Combine(Job, "sound.wav"));
        Heard(_show.Knock("knock.wav", 2, 1), 2).Write(path);
        worker = Started(path);
        var words = (await Assert.ThrowsAsync<InvalidOperationException>(() => Next(worker, "done"))).Message;
        Assert.Contains("'sound.wav'", words, StringComparison.Ordinal);
        Assert.DoesNotContain(Job, words, StringComparison.Ordinal);
        Assert.Equal(1, await Ended(worker));
        Directory.Delete(Path.Combine(Job, "sound.wav"));

        // Held while the sound is made, or as soon as it is; let go of there.
        Heard(_show.At("knock.wav"), 600).Write(path);
        worker = Started(path);
        await worker.StandardInput.WriteLineAsync(WorkerProtocol.Knobs(new WorkerKnobs("paused", 1, 1, false)));
        Assert.True((await Next(worker, "held")).On);
        await worker.StandardInput.WriteLineAsync("""{"t":"cancel"}""");
        Assert.Contains("cancelled", (await Assert.ThrowsAsync<InvalidOperationException>(() => Next(worker, "done"))).Message, StringComparison.Ordinal);
        Assert.Equal(1, await Ended(worker));
        Assert.DoesNotContain(Directory.EnumerateFiles(Job), f => f.EndsWith(".wav", StringComparison.Ordinal));
    }

    /// <summary>The network sockets a process holds, by the kernel's own tables.</summary>
    private static string[] Sockets(int pid)
    {
        var held = Directory.EnumerateFileSystemEntries($"/proc/{pid}/fd").Select(f => new FileInfo(f).LinkTarget ?? "").ToHashSet();
        return [.. ((string[])["tcp", "tcp6", "udp", "udp6"]).Where(table => File.Exists($"/proc/{pid}/net/{table}")).SelectMany(table => File.ReadLines($"/proc/{pid}/net/{table}").Skip(1)
            .Where(row => held.Contains($"socket:[{row.Split(' ', StringSplitOptions.RemoveEmptyEntries)[9]}]")).Select(row => table + row))];
    }

    [Host.FfmpegFact]
    public async Task AHeldJobIsCancelledAndOneWhoseEngineWentEnds()
    {
        foreach (var gone in (bool[])[false, true])
        {
            var worker = Started(Asked(Coded(), "flat.mov", "code.mov"));
            await worker.StandardInput.WriteLineAsync(WorkerProtocol.Knobs(new WorkerKnobs("paused", 1, 1, false)));
            Assert.True((await Next(worker, "held")).On);
            if (gone)
                worker.StandardInput.Close();
            else
                await worker.StandardInput.WriteLineAsync("""{"t":"cancel"}""");
            Assert.Contains("cancelled", (await Assert.ThrowsAsync<InvalidOperationException>(() => Next(worker, "done"))).Message, StringComparison.Ordinal);
            Assert.Equal(1, await Ended(worker));
        }
    }

    [Host.FfmpegFact]
    public async Task WhatCannotBeMadeIsSaidAndNoFileIsCalledDone()
    {
        var gone = Coded() with { Media = [ExportShow.Clip("md_gone", _show.At("nowhere", "gone.mp4"), 3)] };
        gone = gone with { Outputs = [HostRig.Screen("op_plain", SourceRef.Media("md_gone"), 64, 48)] };
        var worker = Started(Asked(gone, "plain.mov"));
        var words = (await Assert.ThrowsAsync<InvalidOperationException>(() => Next(worker, "done"))).Message;
        Assert.Contains("gone.mp4", words, StringComparison.Ordinal);
        Assert.Equal(1, await Ended(worker));
    }

    [Theory]
    [InlineData("../flat.mov", "code.mov")]
    [InlineData("flat.mov", "FLAT.mov")]
    [InlineData("flat.mov")]
    [InlineData("flat.mov", "code.mp4")]
    public void ARequestThatNamesAnotherPlaceOrNotEveryFileIsRefused(params string[] files) =>
        Assert.Throws<ExportException>(() => ExportJob.Read(Asked(Coded(), files)));

    [Fact]
    public void ARequestForAnotherKindThanItsFilesIsRefused()
    {
        Assert.Equal("av1", ExportJob.Read(Asked(ExportFormat.Av1, Coded(), "flat.mp4", "code.mp4")).Format);
        Assert.Throws<ExportException>(() => ExportJob.Read(Asked(ExportFormat.Av1, Coded(), "flat.mp4", "code.mov")));
        Assert.Throws<ExportException>(() => ExportJob.Read(Asked(new ExportFormat("h264", "H.264", ".mp4"), Coded(), "flat.mp4", "code.mp4")));
    }

    [Fact]
    public void ARequestReadsBackAsItWasWritten()
    {
        var show = Coded();
        var path = Asked(show, "flat.mov", "code.mov");
        var job = ExportJob.Read(path);
        Assert.Equal((Frames, ExportShow.NodeId, ExportShow.Rate), (job.Frames, job.Request.NodeId, job.Request.Rate));
        Assert.Equal(["op_flat", "op_code"], job.Request.Outputs.AsEnumerable());
        Assert.Equal(ExportShow.Request(show, null).Project, job.Request.Project);
        Assert.Throws<ExportException>(() => ExportJob.Read(Cut(path)));
    }

    /// <summary>The same file, half written.</summary>
    private static string Cut(string path)
    {
        var text = File.ReadAllText(path);
        File.WriteAllText(path, text[..(text.Length / 2)]);
        return path;
    }
}
