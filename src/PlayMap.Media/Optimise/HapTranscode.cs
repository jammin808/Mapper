using System.Diagnostics;
using FFmpeg.AutoGen;
using PlayMap.Core.Media.Hap;
using PlayMap.Core.Media.Optimise;
using PlayMap.Core.Model;
using PlayMap.Media.Ffmpeg;
using PlayMap.Media.Frames;

namespace PlayMap.Media.Optimise;

/// <summary>Turns one decoded picture (straight RGBA, rows tight) into one HAP frame in <paramref name="packet"/> (grown as
/// needed); answers the frame's length.</summary>
public delegate int HapFrameEncoder(ReadOnlySpan<byte> rgba, int width, int height, ref byte[] packet);

/// <summary>What a transcode is asked: the source file, the .mov it writes, the codec, whether the source's audio is copied,
/// whether hardware decode is allowed, the decoder's threads (0 = FFmpeg's choice) and how many frames are compared with the
/// source afterwards (first, middle and last at three).</summary>
public sealed record HapTranscodeRequest(string Source, string Output, HapCodec Codec)
{
    public bool CopyAudio { get; init; } = true;
    public bool AllowHardware { get; init; }
    public int Threads { get; init; }
}

/// <summary>What a transcode made: frames written, the picture's size, the audio's fate in words ("aac copied", "no audio",
/// or why it was left out), the quality measured on the sampled frames through FFmpeg's own HAP decoder, and every packet of the
/// file parsed as a HAP frame of its codec.</summary>
public sealed record HapTranscodeResult(long Frames, int Width, int Height, string Audio, VersionQuality Quality, long Parsed)
{
    /// <summary>What the version does not keep of its source ("16-bit pictures, 8-bit version"); "" when nothing is said.</summary>
    public string Note { get; init; } = "";
}

/// <summary>Progress of a transcode: frames done, the frames expected (from the stream's duration and rate; 0 = unknown) and the
/// pace of the last second.</summary>
public readonly record struct HapTranscodeProgress(long Frames, long Expected, double Fps);

/// <summary>Source → HAP .mov in one pass: the video decoded in order (hardware only when asked), each picture converted to
/// RGBA (the frame's own matrix and range) and handed to the encoder; the HAP frames written with the source's timestamps, and
/// the source's audio stream-copied with its own (when the mov muxer takes the codec — AAC, PCM, ALAC among them). After the
/// trailer the file is read back: every packet must parse as a frame of the codec, and the sampled frames, decoded by FFmpeg's
/// HAP decoder, are compared with the source's in PSNR over RGB. The caller paces it between frames (<c>afterFrame</c>) and
/// stops it with the token; a stopped transcode leaves a partial file the caller deletes.</summary>
public static unsafe class HapTranscode
{
    public static HapTranscodeResult Run(HapTranscodeRequest request, HapFrameEncoder encode, Action<HapTranscodeProgress>? progress,
        Action<double>? afterFrame, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(encode);
        FfmpegLoader.EnsureLoaded();
        using var input = MediaInput.Open(request.Source);
        var video = input.BestStream(AVMediaType.AVMEDIA_TYPE_VIDEO);
        if (video < 0)
            throw new MediaOpenException(MediaProblem.NoStream, $"{Path.GetFileName(request.Source)} has no video stream");
        var audio = request.CopyAudio ? input.BestStream(AVMediaType.AVMEDIA_TYPE_AUDIO) : -1;
        input.KeepOnly(video, audio);
        var vin = input.Stream(video);
        var expected = ExpectedFrames(input, video);
        // The container's own count, when it keeps one: the frames the version must hold.
        var counted = vin->nb_frames > 0 ? vin->nb_frames : 0;
        using var decoder = StreamDecoder.Open(vin, new DecoderOptions { AllowHardware = request.AllowHardware, Threads = request.Threads });
        using var mux = new HapMux(new HapOutput(request.Output), request.Codec, HapTrack.Of(vin, input.FrameRate(video)), audio >= 0 ? input.Stream(audio) : null);
        var samples = new KeptFrames(expected);
        using var scaler = new RgbaScaler();
        var packet = ffmpeg.av_packet_alloc();
        var frame = ffmpeg.av_frame_alloc();
        byte[] hap = [];
        long frames = 0;
        var width = vin->codecpar->width;
        var height = vin->codecpar->height;
        var clock = Stopwatch.StartNew();
        var second = 0L;
        var secondFrames = 0L;
        var fps = 0.0;
        var paced = 0.0;
        try
        {
            var ended = false;
            while (!ended)
            {
                ct.ThrowIfCancellationRequested();
                var r = ffmpeg.av_read_frame(input.Format, packet);
                if (r < 0 && r != ffmpeg.AVERROR_EOF)
                    throw new FfmpegException($"reading {Path.GetFileName(request.Source)} after frame {frames}", r);
                if (r < 0)
                {
                    ended = true;
                    FfmpegUtil.Check(ffmpeg.avcodec_send_packet(decoder.Context, null), "decoder drain");
                }
                else if (packet->stream_index == audio)
                {
                    mux.WriteAudio(packet);
                    continue;
                }
                else if (packet->stream_index != video)
                {
                    ffmpeg.av_packet_unref(packet);
                    continue;
                }
                else
                {
                    var sent = ffmpeg.avcodec_send_packet(decoder.Context, packet);
                    ffmpeg.av_packet_unref(packet);
                    if (sent < 0 && sent != FfmpegUtil.ErrorAgain)
                        throw new FfmpegException($"{decoder.Name} refused frame {frames + 1}", sent);
                }
                while (true)
                {
                    var got = ffmpeg.avcodec_receive_frame(decoder.Context, frame);
                    if (got == FfmpegUtil.ErrorAgain || got == ffmpeg.AVERROR_EOF)
                        break;
                    FfmpegUtil.Check(got, $"{decoder.Name} frame {frames + 1}");
                    ct.ThrowIfCancellationRequested();
                    var picture = decoder.TransferIfHardware(frame);
                    var rgba = scaler.Convert(picture);
                    width = picture->width;
                    height = picture->height;
                    var len = encode(rgba, width, height, ref hap);
                    var pts = frame->best_effort_timestamp != ffmpeg.AV_NOPTS_VALUE ? frame->best_effort_timestamp : frame->pts;
                    mux.WriteVideo(hap.AsSpan(0, len), pts, frame->duration);
                    samples.Offer(frames, FfmpegUtil.ToNs(pts == ffmpeg.AV_NOPTS_VALUE ? 0 : pts - input.StartTs(video), vin->time_base) / 1_000_000, rgba, drawn: true);
                    ffmpeg.av_frame_unref(frame);
                    frames++;
                    secondFrames++;
                    var now = clock.ElapsedMilliseconds;
                    if (now - second >= 1000)
                    {
                        fps = secondFrames * 1000.0 / Math.Max(1, now - second);
                        second = now;
                        secondFrames = 0;
                    }
                    progress?.Invoke(new HapTranscodeProgress(frames, Math.Max(expected, frames), fps));
                    // The frame's whole cost since the last rest — demux, decode, convert, encode, mux — is what the pace rests against.
                    afterFrame?.Invoke(clock.Elapsed.TotalMilliseconds - paced);
                    paced = clock.Elapsed.TotalMilliseconds;
                }
            }
            mux.Finish();
        }
        finally
        {
            ffmpeg.av_frame_free(&frame);
            ffmpeg.av_packet_free(&packet);
        }
        if (frames == 0)
            throw new MediaOpenException(MediaProblem.DecodeFailed, $"{decoder.Name} gave no picture");
        if (counted > 0 && frames < counted - 1)
            throw new InvalidDataException($"{Path.GetFileName(request.Source)} holds {counted} frames; {frames} decoded — the version would be short");
        var (quality, parsed) = Verify(request.Output, request.Codec, frames, width, height, samples, ct);
        return new HapTranscodeResult(frames, width, height, mux.AudioWords, quality, parsed);
    }

    private static long ExpectedFrames(MediaInput input, int video)
    {
        var s = input.Stream(video);
        if (s->nb_frames > 0)
            return s->nb_frames;
        var rate = input.FrameRate(video);
        var ns = input.DurationNs(video);
        return rate.num > 0 && rate.den > 0 && ns > 0 ? (long)Math.Round(ns / 1e9 * rate.num / rate.den) : 0;
    }

    /// <summary>Reads the written file back: every packet parses as a HAP frame of the codec, and the sampled frames decoded by
    /// FFmpeg's HAP decoder are compared with the source's.</summary>
    internal static (VersionQuality Quality, long Parsed) Verify(string output, HapCodec codec, long frames, int width, int height, KeptFrames samples, CancellationToken ct)
    {
        using var input = MediaInput.Open(output);
        var video = input.BestStream(AVMediaType.AVMEDIA_TYPE_VIDEO);
        if (video < 0)
            throw new InvalidDataException("the written file has no video stream");
        input.KeepOnly(video);
        // One thread: a frame-threaded decoder holds a picture back, and each sampled packet is decoded on its own.
        using var decoder = StreamDecoder.Open(input.Stream(video), new DecoderOptions { AllowHardware = false, Threads = 1 });
        using var scaler = new RgbaScaler();
        var parser = new HapFrame();
        var packet = ffmpeg.av_packet_alloc();
        var frame = ffmpeg.av_frame_alloc();
        long parsed = 0;
        var results = new List<(double Psnr, long AtMs)>();
        try
        {
            var ended = false;
            while (!ended)
            {
                ct.ThrowIfCancellationRequested();
                var read = ffmpeg.av_read_frame(input.Format, packet);
                if (read < 0 && read != ffmpeg.AVERROR_EOF)
                    throw new FfmpegException("reading the written file back", read);
                if (read < 0)
                {
                    ended = true;
                    ffmpeg.avcodec_send_packet(decoder.Context, null);
                }
                else if (packet->stream_index != video)
                {
                    // Packets the stream probe buffered before the other streams were discarded.
                    ffmpeg.av_packet_unref(packet);
                    continue;
                }
                else
                {
                    if (!parser.TryParse(new ReadOnlySpan<byte>(packet->data, packet->size), width, height, codec, out _))
                        throw new InvalidDataException("the written file does not read back: " + parser.Words(parsed));
                    var index = parsed++;
                    // HAP is intra-only: only the sampled frames are decoded, so the check costs three decodes, not the clip's.
                    if (!samples.TryGet(index, out var source, out var atMs))
                    {
                        ffmpeg.av_packet_unref(packet);
                        continue;
                    }
                    var sent = ffmpeg.avcodec_send_packet(decoder.Context, packet);
                    ffmpeg.av_packet_unref(packet);
                    if (sent < 0)
                        throw new FfmpegException($"FFmpeg's HAP decoder refused frame {index} of the written file", sent);
                    if (ffmpeg.avcodec_receive_frame(decoder.Context, frame) != 0)
                        throw new InvalidDataException($"FFmpeg's HAP decoder gave no picture for frame {index} of the written file");
                    var back = scaler.Convert(frame);
                    var psnr = codec is HapCodec.HapAlpha or HapCodec.HapQAlpha
                        ? Math.Min(Psnr.Seen(back, source), Psnr.Alpha(back, source))
                        : Psnr.Rgb(back, source);
                    results.Add((psnr, atMs));
                    ffmpeg.av_frame_unref(frame);
                }
            }
        }
        finally
        {
            ffmpeg.av_frame_free(&frame);
            ffmpeg.av_packet_free(&packet);
        }
        if (parsed != frames)
            throw new InvalidDataException($"the written file holds {parsed} frames; {frames} were encoded");
        if (results.Count == 0)
            throw new InvalidDataException("no sampled frame decoded back from the written file");
        var worst = results.MinBy(r => r.Psnr);
        return (new VersionQuality(Math.Round(results.Average(r => r.Psnr), 2), Math.Round(worst.Psnr, 2), results.Count, worst.AtMs), parsed);
    }
}
