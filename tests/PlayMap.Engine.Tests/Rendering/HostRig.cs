using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;
using PlayMap.Core.Media;
using PlayMap.Core.Model;
using PlayMap.Core.Time;
using PlayMap.Core.Wire;
using PlayMap.Engine.Rendering;
using PlayMap.Media;
using PlayMap.Media.Ffmpeg;

namespace PlayMap.Engine.Tests.Rendering;

/// <summary>The render host tests run one at a time, apart from every other test: each owns a GL context on
/// its own thread, and one of them takes the process's display away for a moment.</summary>
[CollectionDefinition("render host", DisableParallelization = true)]
public sealed class RenderHostCollection;

/// <summary>An engine on a hand-moved clock with a render host started on it (headless unless asked), a
/// node id of its own (the preview rings are files shared by every process of this user), and the helpers
/// the tests read pictures with.</summary>
internal sealed class HostRig : IAsyncDisposable
{
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    /// <summary>The window system's own context word: what a hidden context is made on when EGL is not asked for.</summary>
    public static string NativeContext => OperatingSystem.IsWindows() ? "wgl" : OperatingSystem.IsMacOS() ? "cocoa" : "glx";

    /// <summary>The binding GL answers for such a context (STATE's machine.gl): WGL on Windows, CGL on macOS, GLX elsewhere.</summary>
    public static string NativeBinding => OperatingSystem.IsWindows() ? "wgl" : OperatingSystem.IsMacOS() ? "cgl" : "glx";

    /// <summary>The binding the committed fixtures were written through: Linux under X.</summary>
    public const string FixtureBinding = "glx";

    /// <summary>Why a context through the fixtures' binding imports nothing, as the fixtures read it.</summary>
    private const string FixtureWhy = "the render context is GLX: dmabuf imports need an EGL context (an ES or surfaceless context, or Wayland)";

    /// <summary>Why a context through this machine's own binding imports nothing: on Windows zero-copy is the Direct3D 11 output
    /// path's, and no other platform has a decoder that shares its frames with GL.</summary>
    private static string NativeWhy =>
        OperatingSystem.IsWindows() ? "the render context is WGL: zero-copy on Windows needs the Direct3D 11 output path (PRESENT PATH DXGI)"
        : OperatingSystem.IsMacOS() ? "the render context is CGL: no decoder on this platform shares its frames with GL"
        : FixtureWhy;

    /// <summary>STATE.decode.platform as the committed fixtures read it. When the context came through this machine's own binding,
    /// the words that name it — <c>gl</c>, the share's <c>describe</c> — are first asserted to name exactly that binding and the
    /// <c>why</c> to be this platform's whole reason, then read as the fixtures' (GLX's); an EGL context's words, and every other
    /// word, are left to the comparison.</summary>
    public static void DecodeBindingAsFixture(JsonObject platform)
    {
        ArgumentNullException.ThrowIfNull(platform);
        if ((string?)platform["gl"] != NativeBinding)
            return;
        var own = $"OpenGL through {NativeBinding.ToUpperInvariant()}:";
        var describe = (string?)platform["describe"];
        Assert.True(describe is not null && describe.StartsWith(own, StringComparison.Ordinal),
            $"decode.platform.describe names this machine's binding ({own}): '{describe}'");
        Assert.Equal(NativeWhy, (string?)platform["why"]);
        platform["gl"] = FixtureBinding;
        platform["describe"] = $"OpenGL through {FixtureBinding.ToUpperInvariant()}:" + describe[own.Length..];
        platform["why"] = FixtureWhy;
    }

    private static readonly SessionInfo Desk = SessionInfo.Desk("t");

    private HostRig(ManualClock clock, EngineCore engine, RenderHost host, Core.Machine.EngineBeatMemory beat)
    {
        Beat = beat;
        Clock = clock;
        Engine = engine;
        Host = host;
    }

    public ManualClock Clock { get; }
    public EngineCore Engine { get; }
    public RenderHost Host { get; }

    /// <summary>The heartbeat every rig's render thread writes, as a supervised node's does, so every allocation fence counts it.</summary>
    public Core.Machine.EngineBeatMemory Beat { get; }

    public static HostRig Start(Project project, IMediaBackend? media = null, RenderHostOptions? options = null, ManualClock? clock = null,
        Func<EngineServices, EngineServices>? services = null)
    {
        var host = RenderHost.TryCreate(options ?? RenderHostOptions.Default with { Windows = false }, out var why)
            ?? throw new InvalidOperationException("no render host: " + why);
        clock ??= new ManualClock(5_000_000_000);
        var parts = EngineServices.ForTests(clock);
        var node = Guid.NewGuid().ToString("N")[..8];
        parts = parts with { Settings = parts.Settings with { NodeId = node }, Outputs = host, Media = media };
        var engine = new EngineCore(services?.Invoke(parts) ?? parts, project);
        // A folder run whatever the test machine holds: STATE's machine.install never reads the host's install key (the output fixture
        // this rig writes carries the folder-run block).
        engine.InstallSource = () => PlayMap.Engine.Install.InstallFacts.NotInstalled;
        engine.InstallReadAgain();
        var beat = Core.Machine.EngineBeatMemory.InProcess();
        host.UseBeat(new Core.Machine.EngineBeatWriter(beat, Environment.ProcessId));
        host.Start(engine);
        return new HostRig(clock, engine, host, beat);
    }

    public async Task<CommandReply> Run(string line)
    {
        Assert.True(WireGrammar.TryParse(line, out var parsed, out var error), error?.Reason);
        return await Engine.HandleAsync(parsed, Desk, CancellationToken.None);
    }

    public async Task Ok(string line)
    {
        var r = await Run(line);
        Assert.True(r.Ok, $"{line} → {r.Payload}");
    }

    /// <summary>An output's picture after the render thread has drawn a couple more frames.</summary>
    public async Task<byte[]> Read(string outputId)
    {
        await Host.FramesAsync(2).WaitAsync(Patience);
        return await Host.ReadOutputAsync(outputId).WaitAsync(Patience) ?? throw new InvalidOperationException($"{outputId} has drawn nothing");
    }

    /// <summary>Reads until the picture satisfies the condition (a decoder opening, a build landing).</summary>
    public async Task<byte[]> ReadUntil(string outputId, Func<byte[], bool> good)
    {
        var waited = Stopwatch.StartNew();
        while (true)
        {
            var px = await Read(outputId);
            if (good(px))
                return px;
            Assert.True(waited.Elapsed < Patience, $"{outputId} never showed what was expected");
        }
    }

    public async ValueTask DisposeAsync()
    {
        await Host.DisposeAsync();
        await Engine.DisposeAsync();
        Beat.Dispose();
    }

    public static (int R, int G, int B) At(byte[] bgra, int width, int x, int y)
    {
        var i = (y * width + x) * 4;
        return (bgra[i + 2], bgra[i + 1], bgra[i]);
    }

    public static Output Screen(string id, SourceRef source, int w, int h, OutputKind kind = OutputKind.Virtual, string display = "") =>
        new(id, id, kind, display, w, h, 60, OutputMode.Source, null, source, new RectD(0, 0, w, h),
            OutputWarp.None, BlendSettings.Default with { Auto3D = false }, ColorTrim.Neutral, [], new RectD(0, 0, w, h), 0, true);

    public static Project WithOutputs(params Output[] outputs) => Project.CreateDefault("Test") with { Outputs = [.. outputs] };
}

/// <summary>The media edge for tests: library items open through PlayMap.Media as the node's own adapter would.</summary>
internal sealed class MediaFiles : IMediaBackend
{
    private int _opened;

    /// <summary>Sources opened (on the provider's workers, two at once when an item prerolls the next).</summary>
    public int Opened => Volatile.Read(ref _opened);

    public Task<MediaImport> ImportAsync(string location, IProgress<double>? progress, CancellationToken ct) =>
        throw new NotSupportedException("tests import nothing");

    public IVideoSource? Open(MediaItem item)
    {
        Interlocked.Increment(ref _opened);
        return MediaSources.Open(item);
    }

    public MediaReadiness Readiness(MediaItem item) => new(true, true, true, true, "ready");

    public string? PathForHash(string contentHash) => null;
}

/// <summary>Clips made at test time by the ffmpeg tool, each frame carrying its index: the top 24 rows are
/// eight 8-pixel blocks, block b white when bit b of the frame number is set.</summary>
internal static class Clips
{
    private static readonly Lazy<string> Folder = new(() => Directory.CreateTempSubdirectory("playmap-stage-tests-").FullName);

    /// <summary>The ffmpeg tool beside the libraries the tests load (the platform's own file name), as <see cref="Host.FfmpegFactAttribute"/>
    /// finds it.</summary>
    public static string Ffmpeg()
    {
        Host.FfmpegFactAttribute.UseDefaultLibraries();
        FfmpegLoader.EnsureLoaded();
        return Host.FfmpegFactAttribute.Tool()
            ?? throw new InvalidOperationException("the ffmpeg tool was not found beside " + Environment.GetEnvironmentVariable(FfmpegLoader.EnvironmentVariable));
    }

    /// <summary>A 64 × 48 H.264 clip at 25 fps, <paramref name="seconds"/> long, every frame its index painted (OpenH264, BSD: test
    /// media is made with LGPL-compatible encoders).</summary>
    public static string Counted(double seconds)
    {
        var path = Path.Combine(Folder.Value, string.Create(CultureInfo.InvariantCulture, $"counted-{seconds:0.##}.mp4"));
        if (File.Exists(path))
            return path;
        var painter = "geq=lum='if(lt(Y,24),if(mod(floor(N/pow(2,floor(X/8))),2),235,16),128)':cb=128:cr=128";
        var args = string.Create(CultureInfo.InvariantCulture,
            $"-hide_banner -loglevel error -y -f lavfi -i color=c=black:s=64x48:r=25:d={seconds} -vf {painter} -c:v libopenh264 -b:v 2M -g 25 -pix_fmt yuv420p \"{path}\"");
        using var p = Process.Start(new ProcessStartInfo(Ffmpeg(), args) { RedirectStandardError = true, UseShellExecute = false })!;
        var err = p.StandardError.ReadToEnd();
        p.WaitForExit();
        Assert.True(p.ExitCode == 0 && File.Exists(path), "ffmpeg: " + err);
        return path;
    }

    /// <summary>A 64 × 48 lossless 4:4:4 clip (FFV1, FFmpeg's own) at 25 fps of one flat colour (an ffmpeg colour word or 0xRRGGBB).</summary>
    public static string Solid(string color, double seconds)
    {
        var path = Path.Combine(Folder.Value, string.Create(CultureInfo.InvariantCulture, $"solid-{color.TrimStart('0', 'x')}-{seconds:0.##}.mkv"));
        if (File.Exists(path))
            return path;
        var args = string.Create(CultureInfo.InvariantCulture,
            $"-hide_banner -loglevel error -y -f lavfi -i color=c={color}:s=64x48:r=25:d={seconds} -c:v ffv1 -g 25 -pix_fmt yuv444p \"{path}\"");
        using var p = Process.Start(new ProcessStartInfo(Ffmpeg(), args) { RedirectStandardError = true, UseShellExecute = false })!;
        var err = p.StandardError.ReadToEnd();
        p.WaitForExit();
        Assert.True(p.ExitCode == 0 && File.Exists(path), "ffmpeg: " + err);
        return path;
    }

    /// <summary>The frame index a counted clip's picture carries (read from a BGRA output of its width).</summary>
    public static int IndexIn(byte[] bgra, int width)
    {
        var n = 0;
        for (var b = 0; b < 8; b++)
            if (HostRig.At(bgra, width, b * 8 + 4, 12).G > 128)
                n |= 1 << b;
        return n;
    }
}
