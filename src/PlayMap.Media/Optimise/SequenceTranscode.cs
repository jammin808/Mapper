using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using FFmpeg.AutoGen;
using PlayMap.Core.Media;
using PlayMap.Core.Media.Hap;
using PlayMap.Core.Media.Optimise;
using PlayMap.Core.Time;
using PlayMap.Media.Ffmpeg;

namespace PlayMap.Media.Optimise;

/// <summary>What a sequence's transcode is asked: the folder or the pattern, the .mov it writes, the codec, the exact rate, and the pictures
/// the project names: how many, their bytes in all, and their hash (<see cref="ContentHasher"/>'s over a sequence).</summary>
public sealed record SequenceTranscodeRequest(string Source, string Output, HapCodec Codec, FrameRate Rate, long Count, long Bytes, string Hash)
{
    /// <summary>Where the file is written to; the disk when null.</summary>
    internal HapOutput? To { get; init; }
}

/// <summary>An image sequence → HAP .mov: picture <c>i</c> at time <c>i</c> in a time base of the rate's own fraction, so the file shows
/// what the sequence shows at every instant. Each picture is held open for reading, hashed and decoded, and the hashes must come to the one
/// the project names: a version is of the pictures that were imported or is not made. For a codec with alpha the colour under clear texels is
/// filled (<see cref="AlphaEdge"/>), and what is read back is compared with that; a codec without alpha takes opaque pictures only. Nothing
/// is stretched or left out: a picture of another size, one that does not decode or one whose decoder calls it damaged fails the run by its
/// name. A picture damaged before the import whose decoder says nothing is made as it decodes. The pictures compared are ones with something
/// drawn in them, for an empty one is equal to anything. Memory is a few pictures' worth, however many there are. Paced and stopped as
/// <see cref="HapTranscode"/> is.</summary>
public static unsafe class SequenceTranscode
{
    /// <summary>What is said when the pictures at a location are not the ones an item names; "" when their number and their bytes in all are
    /// its own. Lists the folder.</summary>
    public static string Unlike(string location, long count, long bytes) => Unlike(location, SequenceFolder.Look(location), count, bytes);

    private static string Unlike(string location, SequenceFolder folder, long count, long bytes)
    {
        if (!ImageSequence.FolderExists(location))
            return "no folder " + SequenceFrames.Shown(ImageSequence.FolderName(location));
        if (folder.Pictures.IsEmpty && folder.Reading.Refused)
            return folder.Reading.Problem;
        if (folder.Pictures.Length != count)
            return Another(string.Create(CultureInfo.InvariantCulture, $"{count}, now {folder.Pictures.Length}"));
        if (folder.Reading.Refused)
            return folder.Reading.Problem;
        if (folder.Reading.Gap.Length > 0)
            return folder.Reading.Gap;
        if (folder.Unread is { } unread)
            return Another(unread.Words);
        return folder.Pictures.Sum(p => p.Length) == bytes ? "" : Another("their size is another now");
    }

    private static string Another(string what) => $"the pictures are not the ones imported ({what}) — import the folder again";

    public static HapTranscodeResult Run(SequenceTranscodeRequest request, HapFrameEncoder encode, Action<HapTranscodeProgress>? progress,
        Action<double>? afterFrame, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(encode);
        if (!request.Rate.IsValid || request.Count < 1)
            throw new ArgumentException("a sequence is made of its pictures, at a rate", nameof(request));
        FfmpegLoader.EnsureLoaded();
        var folder = SequenceFolder.Look(request.Source);
        if (Unlike(request.Source, folder, request.Count, request.Bytes) is { Length: > 0 } unlike)
            throw new InvalidDataException(unlike);
        var pictures = folder.Pictures;
        var alpha = request.Codec is HapCodec.HapAlpha or HapCodec.HapQAlpha;
        var kept = new KeptFrames(pictures.Length);
        var edge = new AlphaEdge();
        using var manifest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var scaler = new RgbaScaler();
        HapMux? mux = null;
        var frame = ffmpeg.av_frame_alloc();
        byte[] hap = [];
        var (width, height, deepest) = (0, 0, 8);
        var clock = Stopwatch.StartNew();
        var second = 0L;
        var secondFrames = 0L;
        var fps = 0.0;
        var paced = 0.0;
        try
        {
            for (var i = 0; i < pictures.Length; i++)
            {
                ct.ThrowIfCancellationRequested();
                var picture = pictures[i];
                var name = SequenceFrames.Shown(picture.Name);
                HapTrack track;
                try
                {
                    // Held from its hash to its last look: on Windows nobody writes it meanwhile, and anywhere its size and time say if one did.
                    using var held = new FileStream(picture.Path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1, FileOptions.SequentialScan);
                    var hash = ContentHasher.Prefix + Convert.ToHexStringLower(SHA256.HashData(held));
                    manifest.AppendData(Encoding.UTF8.GetBytes(picture.Name + " " + hash + "\n"));
                    track = Decode(picture.Path, name, request.Rate, i == 0 ? null : (width, height, SequenceFrames.Shown(pictures[0].Name)), frame);
                }
                catch (Exception ex) when (ex is MediaOpenException or FfmpegException or InvalidDataException or IOException or UnauthorizedAccessException)
                {
                    if (SequencePicture.Of(picture.Path) is var now && now != picture)
                        throw new InvalidDataException(Another(now.Length == SequencePicture.Unreadable ? now.Words : name + " is another now"), ex);
                    var words = picture.Named(ex.Message);
                    throw new InvalidDataException(words.Contains(name, StringComparison.Ordinal) ? words : $"{name}: {words}", ex);
                }
                if (SequencePicture.Of(picture.Path) != picture)
                    throw new InvalidDataException(Another(name + " is another now"));
                var rgba = scaler.Convert(frame);
                (width, height) = (track.Width, track.Height);
                deepest = Math.Max(deepest, Depth(frame));
                ffmpeg.av_frame_unref(frame);
                var (opaque, drawn) = AlphaEdge.Look(rgba);
                if (!alpha && !opaque)
                    throw new InvalidDataException(NotOpaque(picture.Name));
                if (alpha && !opaque)
                    edge.Fill(rgba, width, height);
                mux ??= new HapMux(request.To ?? new HapOutput(request.Output), request.Codec, track, null);
                var len = encode(rgba, width, height, ref hap);
                mux.WriteVideo(hap.AsSpan(0, len), i, 1);
                kept.Offer(i, request.Rate.TimeOf(i) / 1_000_000, rgba, drawn);
                secondFrames++;
                var ms = clock.ElapsedMilliseconds;
                if (ms - second >= 1000)
                {
                    fps = secondFrames * 1000.0 / Math.Max(1, ms - second);
                    second = ms;
                    secondFrames = 0;
                }
                progress?.Invoke(new HapTranscodeProgress(i + 1, pictures.Length, fps));
                afterFrame?.Invoke(clock.Elapsed.TotalMilliseconds - paced);
                paced = clock.Elapsed.TotalMilliseconds;
            }
            if (ContentHasher.Prefix + Convert.ToHexStringLower(manifest.GetHashAndReset()) != request.Hash)
                throw new InvalidDataException(Another("one of them is another now"));
            // One that came or went since the first look: the folder is not what the project names any more, whatever this file holds.
            if (Unlike(request.Source, request.Count, request.Bytes) is { Length: > 0 } later)
                throw new InvalidDataException(later);
            mux!.Finish();
        }
        finally
        {
            ffmpeg.av_frame_free(&frame);
            mux?.Dispose();
        }
        var (quality, parsed) = HapTranscode.Verify(request.Output, request.Codec, pictures.Length, width, height, kept, ct);
        return new HapTranscodeResult(pictures.Length, width, height, "no audio", quality, parsed)
        {
            Note = deepest > 8 ? string.Create(CultureInfo.InvariantCulture, $"{deepest}-bit pictures, 8-bit version") : "",
        };
    }

    /// <summary>Why a codec without alpha does not take a location's first picture: it is not opaque, or it does not decode; "" when it takes
    /// it. The rest are judged as the version is made.</summary>
    public static string FirstRefused(string location)
    {
        FfmpegLoader.EnsureLoaded();
        if (SequenceFolder.Look(location).Pictures is not [var first, ..])
            return Another("none is there");
        var frame = ffmpeg.av_frame_alloc();
        using var scaler = new RgbaScaler();
        try
        {
            Decode(first.Path, SequenceFrames.Shown(first.Name), SequenceRate.Default, null, frame);
            return AlphaEdge.Look(scaler.Convert(frame)).Opaque ? "" : NotOpaque(first.Name);
        }
        catch (Exception ex) when (ex is MediaOpenException or FfmpegException or IOException or UnauthorizedAccessException)
        {
            return first.Named(ex.Message);
        }
        finally
        {
            ffmpeg.av_frame_free(&frame);
        }
    }

    /// <summary>What is said of a picture a codec without alpha does not take.</summary>
    public static string NotOpaque(string name) => SequenceFrames.Shown(name) + " is not opaque — optimise it TO hap-q-alpha";

    /// <summary>Decodes a picture whole into <paramref name="frame"/>: one a decoder would patch is refused. Answers its size, its shape and
    /// its colour tags. One that says it is not <paramref name="first"/>'s size is refused before it is decoded.</summary>
    private static HapTrack Decode(string path, string name, FrameRate rate, (int Width, int Height, string Name)? first, AVFrame* frame)
    {
        using var input = MediaInput.Open(path);
        var stream = input.BestStream(AVMediaType.AVMEDIA_TYPE_VIDEO);
        if (stream < 0)
            throw new MediaOpenException(MediaProblem.NoStream, "no picture in " + name);
        var par = input.Stream(stream)->codecpar;
        SameSize(par->width, par->height);
        input.KeepOnly(stream);
        using var decoder = StreamDecoder.Open(input.Stream(stream), new DecoderOptions { AllowHardware = false, TellDamage = true });
        if (!FirstFrame.Decode(input, stream, decoder, frame))
            throw new MediaOpenException(MediaProblem.DecodeFailed, $"{decoder.Name} gave no picture from {name}");
        if (frame->decode_error_flags != 0 || (frame->flags & ffmpeg.AV_FRAME_FLAG_CORRUPT) != 0)
            throw new MediaOpenException(MediaProblem.DecodeFailed, name + " is damaged");
        SameSize(frame->width, frame->height);
        return new HapTrack(frame->width, frame->height, new AVRational { num = rate.Denominator, den = rate.Numerator },
            new AVRational { num = rate.Numerator, den = rate.Denominator }, par->sample_aspect_ratio, par->color_primaries, par->color_trc, par->color_space);

        void SameSize(int width, int height)
        {
            if (first is { } f && width > 0 && height > 0 && (width, height) != (f.Width, f.Height))
                throw new InvalidDataException(string.Create(CultureInfo.InvariantCulture, $"{name} is {width}×{height} and {f.Name} is {f.Width}×{f.Height}: a version is of pictures of one size"));
        }
    }

    private static int Depth(AVFrame* frame)
    {
        var desc = ffmpeg.av_pix_fmt_desc_get((AVPixelFormat)frame->format);
        return desc is null ? 8 : desc->comp[0].depth;
    }
}
