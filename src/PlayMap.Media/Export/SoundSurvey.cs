using System.Globalization;
using FFmpeg.AutoGen;
using PlayMap.Core.Export;
using PlayMap.Media.Ffmpeg;

namespace PlayMap.Media.Export;

/// <summary>What a sound's file is like where an item plays it, read before a file is made of it. The decoder the air sounds files through goes on
/// past what it cannot read, so an audience is spared a stop; an export says it.</summary>
internal static unsafe class SoundSurvey
{
    private const long Ms = 1_000_000;

    /// <summary>What a file may lose, or lack at its end, before a word is said of it: under these no ear misses it.</summary>
    private const long LostNs = 100 * Ms, ShortNs = 250 * Ms;

    /// <summary>How long before the item's place the reading begins: a decoder set down in a file's middle needs a little of it to find its feet.</summary>
    private const long RunInNs = 500 * Ms;

    /// <summary>What a person is told of the item's sound ("" for nothing): that it ends before its item, or is not beside its picture. Throws
    /// where part of it cannot be read.</summary>
    public static string Of(RunSound sound, Action between)
    {
        var name = Path.GetFileName(sound.File);
        var until = sound.MediaNs + (long)((sound.UntilNs - sound.FromNs) * sound.Rate);
        using var input = MediaInput.Open(sound.File);
        var stream = input.BestStream(AVMediaType.AVMEDIA_TYPE_AUDIO);
        if (stream < 0)
            throw new MediaOpenException(MediaProblem.NoStream, "no sound");
        var video = input.BestStream(AVMediaType.AVMEDIA_TYPE_VIDEO);
        input.KeepOnly(stream);
        var s = input.Stream(stream);
        var (tb, start) = (s->time_base, input.StartTs(stream));
        // Each stream plays from its own first instant, on the air too.
        var apart = video < 0 ? 0 : FfmpegUtil.ToNs(start, tb) - FfmpegUtil.ToNs(input.StartTs(video), input.Stream(video)->time_base);
        var listed = s->duration > 0 && s->duration != ffmpeg.AV_NOPTS_VALUE
            && input.Format->duration_estimation_method != AVDurationEstimationMethod.AVFMT_DURATION_FROM_BITRATE ? FfmpegUtil.DurationNs(s->duration, tb) : 0;
        if (sound.MediaNs > RunInNs)
            FfmpegUtil.Check(ffmpeg.av_seek_frame(input.Format, stream, start + FfmpegUtil.FromNs(sound.MediaNs - RunInNs, tb), ffmpeg.AVSEEK_FLAG_BACKWARD), "the item's place in its sound");
        using var decoder = StreamDecoder.Open(s, new DecoderOptions { AllowHardware = false });
        var packet = ffmpeg.av_packet_alloc();
        var frame = ffmpeg.av_frame_alloc();
        long next = -1, lost = 0, firstLost = 0, holeAt = -1, hole = 0;
        var whole = false;
        try
        {
            while (!whole)
            {
                between();
                var read = ffmpeg.av_read_frame(input.Format, packet);
                if (read == ffmpeg.AVERROR_EOF)
                    break;
                if (read < 0)
                    throw Damaged(name, Math.Max(0, next));
                if (packet->stream_index == stream)
                {
                    var ts = packet->pts != ffmpeg.AV_NOPTS_VALUE ? packet->pts : packet->dts;
                    var at = ts == ffmpeg.AV_NOPTS_VALUE ? Math.Max(0, next) : FfmpegUtil.ToNs(ts - start, tb);
                    var length = FfmpegUtil.ToNs(packet->duration, tb);
                    whole = at >= until;
                    if (next >= 0 && at - next > LostNs && at > sound.MediaNs && !whole && holeAt < 0)
                        (holeAt, hole) = (next, at - next);
                    if (!Decodes(decoder, packet, frame) && at >= sound.MediaNs && !whole)
                    {
                        firstLost = lost == 0 ? at : firstLost;
                        lost += length;
                    }
                    next = Math.Max(next, at + length);
                }
                ffmpeg.av_packet_unref(packet);
                if (lost >= LostNs)
                    throw Damaged(name, firstLost);
            }
        }
        finally
        {
            ffmpeg.av_frame_free(&frame);
            ffmpeg.av_packet_free(&packet);
        }
        var early = !whole && next >= 0 && next < until - ShortNs;
        if (early && next < listed - ShortNs)
            throw Damaged(name, next);
        return early && video < 0 ? $"{name} ends at {At(next)}, before its item does"
            : holeAt >= 0 ? string.Create(CultureInfo.InvariantCulture, $"{name}'s sound has a hole of {hole / 1e9:0.0} s at {At(holeAt)}: what follows it is early, as on the air")
            : Math.Abs(apart) > LostNs ? string.Create(CultureInfo.InvariantCulture, $"{name}'s sound is {Math.Abs(apart) / 1e9:0.0} s {(apart > 0 ? "early" : "late")}, as on the air")
            : "";
    }

    private static bool Decodes(StreamDecoder decoder, AVPacket* packet, AVFrame* frame)
    {
        var good = ffmpeg.avcodec_send_packet(decoder.Context, packet) >= 0;
        while (true)
        {
            var got = ffmpeg.avcodec_receive_frame(decoder.Context, frame);
            if (got < 0)
                return good && got == FfmpegUtil.ErrorAgain;
            ffmpeg.av_frame_unref(frame);
        }
    }

    private static InvalidDataException Damaged(string name, long atNs) =>
        new($"{name}'s sound cannot be read from {At(atNs)} on: replace the file, or set its item's volume to 0");

    private static string At(long ns) => string.Create(CultureInfo.InvariantCulture, $"{ns / 60_000_000_000}:{ns / 1_000_000_000 % 60:00}");
}
