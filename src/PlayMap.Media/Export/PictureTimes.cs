using FFmpeg.AutoGen;
using PlayMap.Core.Media;
using PlayMap.Core.Time;
using PlayMap.Media.Ffmpeg;

namespace PlayMap.Media.Export;

/// <summary>When each picture of a clip begins, as its container says it, nothing decoded. A decoder that gives a picture for longer than
/// the picture's own length either has nothing newer because the file has nothing newer, or has lost one: this is how the two are told
/// apart.</summary>
public static unsafe class PictureTimes
{
    /// <summary>The times in order, on the clip's timeline as the clip's own source counts it. Reads the whole file.</summary>
    public static long[] Of(string path)
    {
        using var input = MediaInput.Open(path);
        var video = input.BestStream(AVMediaType.AVMEDIA_TYPE_VIDEO);
        if (video < 0)
            throw new MediaOpenException(MediaProblem.NoStream, "no video stream in " + Path.GetFileName(path));
        input.KeepOnly(video);
        var start = input.StartTs(video);
        var tb = input.Stream(video)->time_base;
        var r = input.FrameRate(video);
        var rate = r.num > 0 && r.den > 0 ? new FrameRate(r.num, r.den) : default;
        var times = new List<long>();
        var packet = ffmpeg.av_packet_alloc();
        try
        {
            int read;
            while ((read = ffmpeg.av_read_frame(input.Format, packet)) >= 0)
            {
                var ts = packet->pts != ffmpeg.AV_NOPTS_VALUE ? packet->pts : packet->dts;
                if (packet->stream_index == video && packet->size > 0 && (packet->flags & ffmpeg.AV_PKT_FLAG_DISCARD) == 0 && ts != ffmpeg.AV_NOPTS_VALUE)
                    times.Add(OnGrid(FfmpegUtil.ToNs(ts - start, tb), rate));
                ffmpeg.av_packet_unref(packet);
            }
            if (read != ffmpeg.AVERROR_EOF)
                throw new FfmpegException("reading the times of the pictures", read);
        }
        finally
        {
            ffmpeg.av_packet_free(&packet);
        }
        times.Sort();
        return [.. times];
    }

    // As the sources do: a time within a millisecond of the rate's own is the rate's (some containers store milliseconds).
    private static long OnGrid(long ns, FrameRate rate)
    {
        if (!rate.IsValid)
            return ns;
        var grid = rate.TimeOf(rate.FrameAt(ns + rate.FrameDurationNs / 2));
        return Math.Abs(ns - grid) <= Durations.NsPerMs ? grid : ns;
    }
}
