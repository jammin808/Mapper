using System.Diagnostics;
using System.Globalization;
using FFmpeg.AutoGen;
using PlayMap.Core.Align;
using PlayMap.Core.Effects;
using PlayMap.Core.Media;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Time;
using PlayMap.Engine.Export;
using PlayMap.Engine.Tests.Rendering;
using PlayMap.Media.Audio;
using PlayMap.Media.Export;
using PlayMap.Media.Ffmpeg;
using PlayMap.Media.Optimise;
using PlayMap.Render.Effects;

namespace PlayMap.Engine.Tests.Export;

/// <summary>A show with something of each kind that a file can hold, small, and its files in a folder of its own: a playlist of two clips
/// with a fade between them and a cut to a generator, over a canvas with an image sequence, a tempo-bound layer and particles; two blended
/// projectors on a wall that shows the canvas; an output turned, pinned, masked and with an ISF effect; one with a measured map.</summary>
internal sealed class ExportShow : IDisposable
{
    public const string NodeId = "0e10e10e";
    public const string Run = "ar00e10e10";

    /// <summary>The rate every clip and the export run at.</summary>
    public static readonly FrameRate Rate = new(25, 1);

    /// <summary>Opening is on from 0, Second fades in over 15..24 and is alone from 25, the generator is on from 50.</summary>
    public const long FadeFrom = 15, Alone = 25, Cut = 50;

    /// <summary>A rising bar that TIME alone moves.</summary>
    private const string Sweep = """
        /*{ "ISFVSN": "2", "INPUTS": [ { "NAME": "inputImage", "TYPE": "image" } ] }*/
        void main() {
            float on = step(abs(isf_FragNormCoord.x - fract(TIME * 0.7)), 0.15);
            gl_FragColor = mix(IMG_THIS_PIXEL(inputImage), vec4(1.0, 0.3, 0.1, 1.0), 0.6 * on);
        }
        """;

    public DirectoryInfo Folder { get; } = Directory.CreateTempSubdirectory("playmap-export-");

    public void Dispose() => Folder.Delete(recursive: true);

    public string At(params string[] parts) => Path.Combine([Folder.FullName, .. parts]);

    public static FxAsset Isf(string id, string source) => new(id, id, FxFormat.Isf, "", FxCatalog.ContentHash(source, null)) { Source = source };

    public static FxSlot Slot(string id, string kind, double mix = 1) => new(id, kind, "", ParamSet.Empty, false, mix, FxBlend.Normal, 1, 0);

    public static MediaItem Clip(string id, string path, double seconds) => new(id, id, MediaKind.Video, path, "", 0,
        MediaInfo.Unknown with { DurationNs = (long)(seconds * 1e9), Width = 64, Height = 48, FrameRate = "25", VideoCodec = "h264" }, []);

    /// <param name="outputs">The outputs asked for; every one when none is named.</param>
    public static ExportRequest Request(Project project, string? folder, params string[] outputs)
    {
        if (outputs.Length == 0)
            outputs = [.. project.Outputs.Select(o => o.Id)];
        return new(ProjectJson.Serialize(ExportRequest.Freeze(project, outputs, new HashSet<string>())), folder, NodeId, project.Media,
            [.. project.Playlists.Take(1).Select(l => new ExportStart(l.Id, 0))], [.. outputs], Rate);
    }

    /// <summary>Moving pictures no two of which are alike, encoded.</summary>
    public string Moving(string name, double seconds)
    {
        var path = At(name);
        Ffmpeg("-f lavfi -i testsrc2=s=64x48:r=25:d=" + seconds.ToString(CultureInfo.InvariantCulture) + " -c:v libopenh264 -b:v 2M -pix_fmt yuv420p", path);
        return path;
    }

    /// <summary>A clip whose frames carry their numbers, as HAP.</summary>
    public string Hap(string name, double seconds)
    {
        Ffmpeg($"-i \"{Clips.Counted(seconds)}\" -an -c:v hap", At(name));
        return At(name);
    }

    /// <summary>A folder of numbered pictures, no two alike.</summary>
    public string Pictures(string name, int count)
    {
        Directory.CreateDirectory(At(name));
        Ffmpeg(string.Create(CultureInfo.InvariantCulture, $"-f lavfi -i testsrc2=s=32x24:r=25 -frames:v {count} -start_number 1"), At(name, "p%04d.png"));
        return At(name);
    }

    /// <summary>A folder of pictures that carry their numbers, from 0.</summary>
    public string Numbered(string name, int count)
    {
        Directory.CreateDirectory(At(name));
        Ffmpeg(string.Create(CultureInfo.InvariantCulture, $"-i \"{Clips.Counted(count / 25.0)}\" -start_number 1"), At(name, "p%04d.png"));
        return At(name);
    }

    /// <summary>One file of a folder's numbered pictures at 25 a second, coded as the arguments say.</summary>
    public string FromNumbered(string folder, string name, string codec)
    {
        Ffmpeg($"-framerate 25 -start_number 1 -i \"{Path.Combine(folder, "p%04d.png")}\" {codec}", At(name));
        return At(name);
    }

    /// <summary>A file of this show's folder made by FFmpeg: H.264 and VP8 as the container has them, but for what the arguments say.</summary>
    public string Encoded(string name, string args)
    {
        Ffmpeg(args + (args.Contains("-c:v", StringComparison.Ordinal) ? "" : name.EndsWith(".webm", StringComparison.Ordinal) ? " -c:v libvpx -b:v 2M" : " -c:v libopenh264 -b:v 2M")
            + " -pix_fmt yuv420p", At(name));
        return At(name);
    }

    /// <summary>A file's first picture as FFmpeg reads it, BGRA from the top row.</summary>
    public byte[] First(string file)
    {
        var raw = At("first.raw");
        Ffmpeg($"-i \"{file}\" -frames:v 1 -pix_fmt bgra -f rawvideo", raw);
        return File.ReadAllBytes(raw);
    }

    /// <summary>A silent WAV with a knock of 10 ms at a time in seconds.</summary>
    public string Knock(string name, double seconds, double at)
    {
        var sound = new byte[(int)(seconds * ExportSound.Rate) * ExportSound.FrameBytes];
        sound.AsSpan((int)(at * ExportSound.Rate) * ExportSound.FrameBytes, ExportSound.Rate / 100 * ExportSound.FrameBytes).Fill(0x60);
        File.WriteAllBytes(At(name), [.. ExportSound.Header(sound.Length), .. sound]);
        return At(name);
    }

    /// <summary>The seconds at which a file's sound begins to be loud after a tenth of quiet.</summary>
    public static List<double> Knocks(string file)
    {
        using var decoder = new FfmpegAudioDecoder(file);
        var knocks = new List<double>();
        var block = new float[4800];
        long at = 0, loud = -ExportSound.Rate;
        for (int read; (read = decoder.Read(block)) > 0; at += read)
        {
            for (var n = 0; n < read; n++)
            {
                if (Math.Abs(block[n * 2]) < 0.3)
                    continue;
                if (at + n - loud > ExportSound.Rate / 10)
                    knocks.Add((at + n) / (double)ExportSound.Rate);
                loud = at + n;
            }
        }
        return knocks;
    }

    /// <summary>Every picture of a file as this node's own decoder gives it, BGRA from the top row, in the order they are stored.</summary>
    public static IEnumerable<byte[]> Decoded(string file)
    {
        using var pictures = new Pictured(file);
        while (pictures.Next() is { } picture)
            yield return picture;
    }

    private sealed unsafe class Pictured : IDisposable
    {
        private readonly MediaInput _input;
        private readonly StreamDecoder _decoder;
        private readonly RgbaScaler _scaler = new();
        private readonly int _video;
        private AVPacket* _packet = ffmpeg.av_packet_alloc();
        private AVFrame* _frame = ffmpeg.av_frame_alloc();

        public Pictured(string file)
        {
            _input = MediaInput.Open(file);
            _video = _input.BestStream(AVMediaType.AVMEDIA_TYPE_VIDEO);
            _decoder = StreamDecoder.Open(_input.Stream(_video), new DecoderOptions { AllowHardware = false });
        }

        public byte[]? Next()
        {
            int got;
            while ((got = ffmpeg.avcodec_receive_frame(_decoder.Context, _frame)) == FfmpegUtil.ErrorAgain)
            {
                var read = ffmpeg.av_read_frame(_input.Format, _packet);
                if (read < 0 || _packet->stream_index == _video)
                    ffmpeg.avcodec_send_packet(_decoder.Context, read < 0 ? null : _packet);
                ffmpeg.av_packet_unref(_packet);
            }
            if (got < 0)
                return null;
            var picture = _scaler.Convert(_frame).ToArray();
            for (var i = 0; i < picture.Length; i += 4)
                (picture[i], picture[i + 2]) = (picture[i + 2], picture[i]);
            return picture;
        }

        public void Dispose()
        {
            fixed (AVFrame** frame = &_frame)
                ffmpeg.av_frame_free(frame);
            fixed (AVPacket** packet = &_packet)
                ffmpeg.av_packet_free(packet);
            _scaler.Dispose();
            _decoder.Dispose();
            _input.Dispose();
        }
    }

    private static void Ffmpeg(string args, string path)
    {
        using var p = Process.Start(new ProcessStartInfo(Clips.Ffmpeg(), $"-hide_banner -loglevel error -y {args} \"{path}\"") { RedirectStandardError = true, UseShellExecute = false })!;
        var err = p.StandardError.ReadToEnd();
        p.WaitForExit();
        Assert.True(p.ExitCode == 0, "ffmpeg: " + err);
    }

    public Project Everything()
    {
        MediaItem[] media =
        [
            Clip("md_open", Clips.Counted(3), 3), Clip("md_second", Moving("second.mp4", 3), 3),
            new("md_titles", "Titles", MediaKind.ImageSequence, Pictures("titles", 12), "", 0,
                MediaInfo.Unknown with { DurationNs = 12 * Rate.FrameDurationNs, Width = 32, Height = 24, FrameRate = "25" }, []),
        ];
        var asset = Isf("fa000000e1", Sweep);
        var canvas = new Canvas("cv_main", "Main", 96, 54, "#101820",
        [
            new("ly_list", "Show", SourceRef.Playlist("pl_main"), new RectD(0, 0, 96, 54), 1, LayerBlend.Normal, true),
            new("ly_titles", "Titles", SourceRef.Media("md_titles"), new RectD(4, 4, 32, 24), 0.8, LayerBlend.Normal, true),
            new("ly_bar", "Bar", SourceRef.Generator("gn_motion"), new RectD(50, 6, 40, 20), 0.2, LayerBlend.Normal, true)
            {
                Bindings = [new ParamBinding("opacity", "beat:pulse", 0.7, 0, BindingCurve.Linear, 0)],
            },
            new("ly_sparks", "Sparks", SourceRef.Generator("gn_sparks"), new RectD(0, 0, 96, 54), 0.9, LayerBlend.Add, true),
        ]);
        PlaylistItem Item(string id, SourceRef source, double seconds) => PlaylistItem.For(id, source, id) with { DurationNs = (long)(seconds * 1e9) };
        return Project.CreateDefault("Everything") with
        {
            Media = [.. media],
            FxAssets = [asset],
            Generators =
            [
                new("gn_motion", "Motion", "pattern.motion", ParamSet.Empty),
                new("gn_sparks", "Sparks", "particles.flow", ParamSet.Empty.With("count", 4096)),
            ],
            Playlists =
            [
                new Playlist("pl_main", "Main",
                [
                    Item("it_open", SourceRef.Media("md_open"), 1),
                    Item("it_second", SourceRef.Media("md_second"), 1.4) with { Transition = TransitionKind.Fade, TransitionNs = 400_000_000 },
                    Item("it_motion", SourceRef.Generator("gn_motion"), 2) with { End = EndAction.Hold },
                ], false, null),
            ],
            Canvases = [canvas],
            Stage = Wall(SourceRef.Canvas("cv_main")),
            Outputs =
            [
                Projector("op_left", "pj_left"), Projector("op_right", "pj_right"),
                HostRig.Screen("op_plain", SourceRef.Playlist("pl_main"), 64, 48),
                HostRig.Screen("op_turned", SourceRef.Canvas("cv_main"), 54, 96) with
                {
                    Rotation = 90,
                    Warp = Pinned(0),
                    Masks = [new Mask("mk_edge", "Edge", BezierPath.Rectangle(0.1, 0.1, 0.8, 0.8), MaskMode.Add, 0.05, false, true)],
                    Fx = new([Slot("fx000000e1", FxCatalog.AssetKindId(asset.Id))]),
                },
                HostRig.Screen("op_measured", SourceRef.Canvas("cv_main"), 64, 48) with { Measured = Measured() },
            ],
        };
    }

    /// <summary>A pinned warp, its first corner moved on by some pixels of the 54 × 96 output.</summary>
    public static OutputWarp Pinned(double pixels) =>
        new(true, new CornerPin(new Vec2d(0.06 + pixels / 54, 0.04), new Vec2d(-0.03, 0.02), new Vec2d(-0.05, -0.06), new Vec2d(0.02, -0.03)), null);

    private static Output Projector(string id, string projector) => HostRig.Screen(id, SourceRef.None, 192, 108) with
    {
        Mode = OutputMode.Projector,
        ProjectorId = projector,
        Blend = BlendSettings.Default,
    };

    private static Stage Wall(SourceRef content)
    {
        static Projector At(string id, double x, double aim) => new(id, id, Intrinsics.FromThrowRatio(192, 108, 1.0), LensDistortion.None,
            Pose.LookAt(new Vec3d(x, 0, 4), new Vec3d(aim, 0, 0), Vec3d.UnitY), 0, "#ffffff", false, [], SolveLocks.None, 0);
        return Stage.Empty with
        {
            Meshes = [new MeshAsset("ms_wall", "Wall", MeshOrigin.Primitive, "", "", "plane", ParamSet.Empty.With("width", 6.0).With("height", 3.0).With("segments", 12), 0, 0)],
            Surfaces = [new Surface("sf_wall", "Wall", "ms_wall", Transform3.Identity, [], SurfaceContent.Empty with { Source = content }, 1, [], true, false, "#ffffff", [])],
            Projectors = [At("pj_left", -1.2, -0.9), At("pj_right", 1.2, 0.9)],
        };
    }

    /// <summary>A bowed picture, its files written where the show's folder has them.</summary>
    private MeasuredCorrection Measured()
    {
        const int c = 9, r = 7;
        var warp = new float[c * r * 3];
        for (var k = 0; k < r; k++)
        {
            for (var i = 0; i < c; i++)
            {
                var (n, s, t) = ((k * c + i) * 3, (double)i / (c - 1), (double)k / (r - 1));
                (warp[n], warp[n + 1], warp[n + 2]) = ((float)(s + 0.05 * Math.Sin(Math.PI * t)), (float)(t + 0.04 * Math.Sin(Math.PI * s)), 1);
            }
        }
        var blend = Enumerable.Range(0, 16 * 12).SelectMany(n => new[] { 0.4f + 0.6f * (n % 16) / 15f, 0f, 1f }).ToArray();
        return new MeasuredCorrection(new MeasuredWarp(c, r, $"align/{Run}/warp.pfm", Write("warp.pfm", new FloatMap(c, r, 3, warp)), 0.1), null,
            new MeasuredBlend(16, 12, $"align/{Run}/blend.pfm", Write("blend.pfm", new FloatMap(16, 12, 3, blend))), new MeasuredColor(1, 1, 1, 2.2, 1), 0.1, "", "", Run, 1);
    }

    private string Write(string name, FloatMap map)
    {
        var bytes = Pfm.Write(map);
        Directory.CreateDirectory(At("align", Run));
        File.WriteAllBytes(At("align", Run, name), bytes);
        return Pfm.Hash(bytes);
    }
}
