using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using FFmpeg.AutoGen;
using PlayMap.Core.Media.Hap;
using PlayMap.Core.Model;
using PlayMap.Core.Time;
using PlayMap.Media.Ffmpeg;
using PlayMap.Media.Optimise;

namespace PlayMap.Media.Export;

/// <summary>What was read back from a finished file: its frames, the sampled pictures against those given to it, and its amber word when
/// one of them is soft ("soft at 1:12 (27 dB)"), else "".</summary>
public sealed record ExportFileResult(long Frames, VersionQuality Quality, string Note)
{
    /// <summary>Under this, in dB, a file is broken, not badly compressed.</summary>
    public const double Broken = 20;

    /// <summary>Under this a picture is soft enough to say so: honest HAP Q of fractals and noise is.</summary>
    public const double Soft = 30;

    /// <summary>The sound in it, as its codec.</summary>
    public string Sound { get; init; } = "no audio";

    /// <summary>The result of a file that has every frame; throws for one that is not its pictures.</summary>
    internal static ExportFileResult Of(long frames, VersionQuality quality)
    {
        var worst = string.Create(CultureInfo.InvariantCulture,
            $"at {quality.WorstAtMs / 60_000}:{quality.WorstAtMs / 1000 % 60:00} ({Math.Floor(quality.PsnrMin):0} dB)");
        return quality.PsnrMin < Broken ? throw new InvalidDataException($"the written file is not the picture it was given {worst}")
            : new ExportFileResult(frames, quality, quality.PsnrMin < Soft ? "soft " + worst : "");
    }
}

/// <summary>One output's file as it is made, frame k at k frames of its rate. Frames go in one by one, in order; the file is read back once
/// they are all in, and one that lacks a frame or is not the pictures it was given is refused. One disposed before its
/// <see cref="Finish"/> is no file.</summary>
public interface IExportFile : IDisposable
{
    /// <summary>The next frame: BGRA, rows tight, top row first.</summary>
    void Write(ReadOnlySpan<byte> bgra);

    /// <summary>Ends the file and reads it back, every frame of it and its sound; throws when it is not whole or not what it was given.</summary>
    /// <param name="between">Called between two parts of the reading: it may wait, and what it throws ends it.</param>
    ExportFileResult Finish(Action between, CancellationToken ct);
}

/// <summary>One output's file as HAP Q in a .mov, compared in RGB, a run's sound in it as it is.</summary>
public sealed unsafe class ExportFile : IExportFile
{
    private readonly string _path;
    private readonly (int Width, int Height) _size;
    private readonly FrameRate _rate;
    private readonly long _expected;
    private readonly HapFrameEncoder _encode;
    private readonly HapMux _mux;
    private readonly PcmTrack? _sound;
    private readonly KeptFrames _samples;
    private readonly byte[] _rgba;
    private readonly string? _wav;
    private readonly IncrementalHash _given = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    private byte[] _packet = [];
    private long _frames;

    /// <param name="sound">The run's sound (<see cref="ExportSound"/>); null for a silent file.</param>
    public ExportFile(string path, int width, int height, FrameRate rate, long frames, HapFrameEncoder encode, string? sound = null)
    {
        (_path, _size, _rate, _expected, _encode) = (path, (width, height), rate, frames, encode);
        _wav = sound;
        _samples = new KeptFrames(frames);
        _rgba = new byte[width * height * 4];
        FfmpegLoader.EnsureLoaded();
        _sound = sound is null ? null : new PcmTrack(sound);
        try
        {
            _mux = new HapMux(new HapOutput(path), HapCodec.HapQ, new HapTrack(width, height,
                new AVRational { num = rate.Denominator, den = rate.Numerator }, new AVRational { num = rate.Numerator, den = rate.Denominator },
                new AVRational { num = 1, den = 1 }, AVColorPrimaries.AVCOL_PRI_UNSPECIFIED, AVColorTransferCharacteristic.AVCOL_TRC_UNSPECIFIED,
                AVColorSpace.AVCOL_SPC_UNSPECIFIED), _sound is null ? null : _sound.Stream);
        }
        catch
        {
            _sound?.Dispose();
            _given.Dispose();
            throw;
        }
    }

    public void Write(ReadOnlySpan<byte> bgra)
    {
        var from = MemoryMarshal.Cast<byte, uint>(bgra);
        var to = MemoryMarshal.Cast<byte, uint>(_rgba.AsSpan());
        for (var i = 0; i < to.Length; i++)
            to[i] = (from[i] & 0xFF00FF00) | ((from[i] >> 16) & 0xFF) | ((from[i] & 0xFF) << 16);
        _samples.Offer(_frames, _rate.TimeOf(_frames) / Durations.NsPerMs, _rgba, to.ContainsAnyExcept(0xFF000000u, 0u));
        var length = _encode(_rgba, _size.Width, _size.Height, ref _packet);
        _given.AppendData(_packet, 0, length);
        _mux.WriteVideo(_packet.AsSpan(0, length), _frames++, 1);
        _sound?.Feed(_mux, _rate.TimeOf(_frames));
    }

    /// <summary>What a test does to the written file before it is read back.</summary>
    internal Action? Written { get; init; }

    public ExportFileResult Finish(Action between, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(between);
        _sound?.Feed(_mux, long.MaxValue);
        _mux.Finish();
        _mux.Dispose();
        Written?.Invoke();
        var (quality, parsed) = HapTranscode.Verify(_path, HapCodec.HapQ, _expected, _size.Width, _size.Height, _samples, ct);
        Same(between);
        if (_wav is not null)
            SoundTrack.Check(_path, _wav, ExportSound.Samples(_rate, _expected), between);
        return ExportFileResult.Of(parsed, quality) with { Sound = _mux.AudioWords };
    }

    /// <summary>Every frame of the file is the one it was given there, to the byte: the encoder's own losses are the sampled pictures' to say.</summary>
    private void Same(Action between)
    {
        using var input = MediaInput.Open(_path);
        var video = input.BestStream(AVMediaType.AVMEDIA_TYPE_VIDEO);
        input.KeepOnly(video);
        using var back = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var packet = ffmpeg.av_packet_alloc();
        try
        {
            while (true)
            {
                between();
                var read = ffmpeg.av_read_frame(input.Format, packet);
                if (read == ffmpeg.AVERROR_EOF)
                    break;
                FfmpegUtil.Check(read, "reading the written file back");
                if (packet->stream_index == video)
                    back.AppendData(new ReadOnlySpan<byte>(packet->data, packet->size));
                ffmpeg.av_packet_unref(packet);
            }
        }
        finally
        {
            ffmpeg.av_packet_free(&packet);
        }
        if (!back.GetCurrentHash().AsSpan().SequenceEqual(_given.GetCurrentHash()))
            throw new InvalidDataException("the written file's frames are not the ones it was given");
    }

    public void Dispose()
    {
        _mux.Dispose();
        _sound?.Dispose();
        _given.Dispose();
    }
}
