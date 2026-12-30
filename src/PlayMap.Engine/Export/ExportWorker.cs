using System.Diagnostics;
using System.Text;
using System.Text.Json;
using PlayMap.Core.Export;
using PlayMap.Core.Media.Hap;
using PlayMap.Core.Media.Optimise;
using PlayMap.Core.Model;
using PlayMap.Engine.Optimise;
using PlayMap.Media;
using PlayMap.Media.Export;
using PlayMap.Media.Ffmpeg;
using PlayMap.Render.Platform;

namespace PlayMap.Engine.Export;

/// <summary>"PlayMap export-worker &lt;request.json&gt;": the process that makes one job's files beside its request file, and ends. It
/// lowers its own CPU priority, opens no port, takes no part of a node and reads nothing of one but the files the request names. Every
/// output of a frame is drawn before the next frame is.
///
/// <para>A knobs line that holds stops it between two frames until one that does not; a cancel or stop line, or its input closing (the
/// engine went), ends it. It answers 0 once every file is whole and read back, else 1 with the reason in its failed line; what it had
/// written is the engine's to delete.</para></summary>
public static class ExportWorker
{
    /// <summary>The run's sound beside the files until they have it.</summary>
    internal const string SoundName = "sound.wav";

    public static int Run(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        try
        {
            using var self = Process.GetCurrentProcess();
            self.PriorityClass = ProcessPriorityClass.BelowNormal;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or PlatformNotSupportedException or InvalidOperationException)
        {
            // A system that refuses a lower priority leaves the worker at its own.
        }
        using var said = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
        using var go = new ManualResetEventSlim(true);
        using var stop = new CancellationTokenSource();
        new Thread(() => Listen(go, stop)) { IsBackground = true, Name = "export input" }.Start();
        var folder = "";
        try
        {
            if (args.Length != 2)
                throw new ExportException($"{ExportJob.Word} takes its request file");
            var path = Path.GetFullPath(args[1]);
            folder = Path.GetDirectoryName(path)!;
            Make(ExportJob.Read(path), folder, said.WriteLine, go, stop.Token);
            return 0;
        }
        catch (OperationCanceledException)
        {
            said.WriteLine(WorkerProtocol.Failed("", "cancelled"));
        }
        catch (Exception ex) when (ex is ExportException or MediaOpenException or FfmpegException or FfmpegUnavailableException or InvalidDataException
                                       or IOException or UnauthorizedAccessException or GpuException or NotSupportedException or ArgumentException
                                       or InvalidOperationException or DllNotFoundException)
        {
            // They go to STATE, the journal and the desk: a file of the job's is named there without its folder.
            said.WriteLine(WorkerProtocol.Failed("", folder.Length == 0 ? ex.Message : ex.Message.Replace(folder + Path.DirectorySeparatorChar, "", StringComparison.Ordinal)));
        }
        return 1;
    }

    private static void Make(ExportJob job, string folder, Action<string> say, ManualResetEventSlim go, CancellationToken ct)
    {
        // Its words go to STATE, the journal and the desk: none of this machine's folders in them.
        if (!FfmpegLoader.TryLoad(out _))
            throw new ExportException("this node has no FFmpeg 9 libraries that load");
        var request = job.Request;
        using var hap = job.Format == ExportFormat.HapQ.Id ? new HapEncoding() : null;
        say(WorkerProtocol.Hello(Environment.ProcessId, hap?.Driver ?? "", hap?.Id ?? job.Format));
        var project = ProjectJson.Deserialize(request.Project);
        var files = new List<IExportFile>();
        void Held(long frame)
        {
            ct.ThrowIfCancellationRequested();
            if (go.IsSet)
                return;
            say(WorkerProtocol.Held("", true, frame));
            go.Wait(ct);
            say(WorkerProtocol.Held("", false, frame));
        }
        var sound = request.Sound.IsEmpty ? null : Path.Join(folder, SoundName);
#pragma warning disable VSTHRD002 // The encoder's context is this thread's: it waits for frames drawn on other threads, none of which waits for it.
        ExportEngine? engine = null;
        try
        {
            var heard = "";
            if (sound is not null)
                heard = ExportSound.Write(sound, request.Sound, ExportSound.Samples(request.Rate, job.Frames), () => Held(0));
            // The files first: one that cannot be made is said before anything is drawn. One of them has the run's sound: from every
            // projector's player it would sound as often.
            for (var i = 0; i < job.Files.Length; i++)
            {
                var output = project.FindOutput(request.Outputs[i]) ?? throw new ExportException($"the show has no output {request.Outputs[i]}");
                var path = Path.Join(folder, job.Files[i]);
                files.Add(hap is null ? new Av1File(path, output.Width, output.Height, request.Rate, job.Frames, i == 0 ? sound : null)
                    : new ExportFile(path, output.Width, output.Height, request.Rate, job.Frames, hap.Encode, i == 0 ? sound : null));
            }
            engine = ExportEngine.StartAsync(request, ct).GetAwaiter().GetResult();
            say(WorkerProtocol.Hello(Environment.ProcessId, engine.Renderer, hap?.Id ?? job.Format));
            var clock = Stopwatch.StartNew();
            long said = 0, at = 0;
            for (long k = 0; k < job.Frames; k++)
            {
                Held(k);
                var pictures = engine.FrameAsync(k, ct).GetAwaiter().GetResult();
                for (var i = 0; i < files.Count; i++)
                    files[i].Write(pictures[i]);
                var now = clock.ElapsedMilliseconds;
                if (k > 0 && k < job.Frames - 1 && now - at < 250)
                    continue;
                say(WorkerProtocol.Progress("", k + 1, job.Frames, (k + 1 - said) * 1000.0 / Math.Max(1, now - at)));
                (said, at) = (k + 1, now);
            }
            for (var i = 0; i < files.Count; i++)
            {
                var made = files[i].Finish(() => Held(job.Frames), ct);
                say(WorkerProtocol.Done(request.Outputs[i], made.Frames, made.Quality, made.Sound,
                    string.Join("; ", new[] { made.Note, i == 0 ? heard : "" }.Where(n => n.Length > 0))));
            }
        }
        finally
        {
            foreach (var file in files)
                file.Dispose();
            if (sound is not null)
                File.Delete(sound);
            engine?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
#pragma warning restore VSTHRD002
    }

    /// <summary>HAP Q as the node encodes it: on a graphics context of its own, on the thread that made it.</summary>
    private sealed class HapEncoding : IDisposable
    {
        private readonly IGpuPlatform _platform;
        private readonly IHapBlockEncoder _encoder;
        private readonly HapBlocks _blocks = new();
        private readonly HapPacker _packer = new();
        private readonly Recipe _recipe = Recipe.For(ExportFormat.HapQ.Id, EncodeQuality.Show);

        public HapEncoding()
        {
            var surfaceless = OperatingSystem.IsLinux() && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY"))
                && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"));
            _platform = GpuPlatforms.Create(new PlatformRequest(Surfaceless: surfaceless), new GpuDeviceOptions(CheckErrors: true, DebugOutput: false));
            try
            {
                _encoder = _platform.CreateHapEncoder() ?? throw new ExportException($"the {_platform.Name} platform has no HAP encoder");
                if (!_encoder.Supports(HapCodec.HapQ, _recipe.Quality, out var why))
                    throw new ExportException(why);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public string Driver => $"{_platform.Device.Adapter.Driver} · {_platform.Device.Adapter.Name}";

        public string Id => _encoder.Id;

        public int Encode(ReadOnlySpan<byte> rgba, int w, int h, ref byte[] packet)
        {
            _encoder.Encode(rgba, w, h, HapCodec.HapQ, _recipe.Quality, _blocks);
            return _packer.Pack(_blocks, _recipe.ChunksFor(w), _recipe.SecondStage, _recipe.RawBelowGain, ref packet);
        }

        public void Dispose()
        {
            _blocks.Dispose();
            _encoder?.Dispose();
            _platform.Dispose();
        }
    }

    /// <summary>The engine's lines, until its end of them closes.</summary>
    private static void Listen(ManualResetEventSlim go, CancellationTokenSource stop)
    {
        using var input = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8);
        while (input.ReadLine() is { } line)
        {
            try
            {
                using var doc = JsonDocument.Parse(line);
                switch (doc.RootElement.TryGetProperty("t", out var t) ? t.GetString() : "")
                {
                    case "knobs" when WorkerProtocol.ParseKnobs(doc.RootElement) is { } knobs:
                        if (knobs.Holds)
                            go.Reset();
                        else
                            go.Set();
                        break;
                    case "cancel" or "stop":
                        stop.Cancel();
                        break;
                }
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException)
            {
                // A line that is not one of ours changes nothing (fail closed).
            }
        }
        try
        {
            stop.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The job had ended first.
        }
    }
}
