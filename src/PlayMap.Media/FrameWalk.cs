using System.Collections.Concurrent;
using System.Globalization;
using FFmpeg.AutoGen;
using PlayMap.Core.Content;
using PlayMap.Core.Threading;
using PlayMap.Core.Time;
using PlayMap.Media.Ffmpeg;
using PlayMap.Media.Frames;
using PlayMap.Media.Stills;

namespace PlayMap.Media;

/// <summary>One picture of a recording as 8-bit grey, rows tight: its time by the file's own clock, the first picture's being 0. A video
/// whose picture carries luma keeps it as the file holds it, whatever its range: grey is compared with grey beside it, never with a
/// level. <see cref="Damaged"/> when the file's bytes are broken here or in a picture this one is built on: what it shows was then patched
/// by the decoder, and is nothing the recording saw.</summary>
public sealed record GreyPicture(long TimeNs, int Width, int Height, byte[] Grey)
{
    public bool Damaged { get; init; }
}

/// <summary>
/// Every picture of a recording once, in the order they are shown: a video file, or a folder of numbered stills. Nothing is dropped to
/// keep time, as playback drops, and the pictures a decoder still holds at the file's end are taken out of it. The decoder is always
/// the software one, so what is read never depends on the machine's GPU.
///
/// <para>A file it cannot open throws (<see cref="MediaOpenException"/>). One that fails later ends the walk where it fails and says so
/// in <see cref="Stopped"/>: the pictures before it stand, and nobody may call the recording whole. So does one that ends sooner than its
/// own header says, or that holds pictures the decoder could not give.</para>
///
/// <para><b>A broken picture</b> is one its decoder marked, or whose packet the container calls corrupt. The pictures after it up to the
/// next key picture may be built on it, and so may the B pictures shown just before it: all of them are <see
/// cref="GreyPicture.Damaged"/>. Broken bytes that still say something a decoder can follow are noticed by nobody, and in a codec that
/// checks nothing (VP9, AV1, DNxHD, uncompressed) no others are.</para>
///
/// <para>One thread walks.</para>
/// </summary>
public sealed unsafe class FrameWalk : IDisposable
{
    /// <summary>The most pictures walked, and the most pixels of one.</summary>
    public const int MaxPictures = 500_000;
    public const long MaxPixels = 1L << 26;

    /// <summary>What a decoder may allocate for one: a codec's own blocks reach a little past the picture's edge.</summary>
    private const long MostDecoded = MaxPixels + 64L * FrameCodeReader.MaxSide;

    /// <summary>The most B pictures held back until the picture they may be built on is seen: H.264's most reference pictures.</summary>
    private const int MostHeld = 16;

    private readonly IReadOnlyList<(string Path, long TimeNs)>? _stills;
    private readonly MediaInput? _input;
    private readonly StreamDecoder? _decoder;
    private readonly int _stream;
    private AVPacket* _packet;
    private AVFrame* _frame;
    private SwsContext* _sws;
    private bool _drained;
    private bool _done;
    private long _first = long.MinValue;
    private long _lastNs = -1;

    private readonly List<GreyPicture> _held = [];
    private readonly Queue<GreyPicture> _ready = [];
    private bool _ended;

    /// <summary>The pictures the decoder gave, and of the last one its packet's number, whether it is a key picture and whether it is a B picture.</summary>
    private int _taken;
    private bool _key;
    private long _number;
    private bool _between;

    /// <summary>Packets are numbered as they go in, and each picture carries its packet's number out. What came after the last broken one
    /// is good again from the first key picture whose packet went in after it: a decoder that puts pictures in order still holds older
    /// ones, a key picture among them, when it meets the broken one.</summary>
    private long _packets;
    private long _brokenAt = -1;
    private bool _broken;

    /// <summary>The times the decoder gave nothing for what it was given, in all and since the file's end.</summary>
    private int _failed;
    private int _failedAtEnd;

    /// <summary>Where the last packet of any stream ends, by the container's clock.</summary>
    private long _endNs = long.MinValue;

    /// <summary>The same for the pictures alone.</summary>
    private long _picturesEndNs = long.MinValue;

    private FrameWalk(IReadOnlyList<(string, long)> stills, bool numbered)
    {
        _stills = stills;
        Words = string.Create(CultureInfo.InvariantCulture,
            $"{stills.Count} stills{(numbered ? "" : " in the order of their names, which have no numbers: one left out would read as the output's")}");
    }

    private FrameWalk(MediaInput input, int stream, StreamDecoder decoder)
    {
        _input = input;
        _stream = stream;
        _decoder = decoder;
        _packet = ffmpeg.av_packet_alloc();
        _frame = ffmpeg.av_frame_alloc();
        var rate = input.FrameRate(stream);
        Turn = Marked(input.Stream(stream)->codecpar);
        Words = string.Create(CultureInfo.InvariantCulture,
            $"{decoder.Name}, {(rate.den > 0 ? rate.num / (double)rate.den : 0):0.###} pictures a second by the file{(Turn == 0 ? "" : $", turned by {Turn} as the file is marked")}");
    }

    /// <summary>How far clockwise the file says its pictures are to be turned to be seen as they were filmed, in quarter turns: a phone held
    /// upright films on its side and marks the file.</summary>
    private static int Marked(AVCodecParameters* par)
    {
        var mark = ffmpeg.av_packet_side_data_get(par->coded_side_data, par->nb_coded_side_data, AVPacketSideDataType.AV_PKT_DATA_DISPLAYMATRIX);
        if (mark is null || mark->size < 9 * sizeof(int))
            return 0;
        var matrix = new int_array9();
        for (uint i = 0; i < 9; i++)
            matrix[i] = ((int*)mark->data)[i];
        var against = ffmpeg.av_display_rotation_get(matrix);
        return double.IsFinite(against) ? (int)((((Math.Round(against / -90) % 4) + 4) % 4) * 90) : 0;
    }

    /// <summary>What is walked, in words.</summary>
    public string Words { get; }

    /// <summary>How far clockwise the pictures are to be turned by the file's own mark: 0, 90, 180 or 270. They are given as the file holds
    /// them, and read turned by this unless another turn is asked for.</summary>
    public int Turn { get; }

    /// <summary>The pictures given so far.</summary>
    public int Count { get; private set; }

    /// <summary>Why the walk ended before the recording did; "" while it goes on and when it ended with it.</summary>
    public string Stopped { get; private set; } = "";

    /// <summary>Opens a video file or a folder of stills. A folder has no clock: its pictures are <paramref name="stills"/> a second, each
    /// at the time of the number its name ends with, so a number left out is a gap in the recording and not in what it shows. A name out
    /// of the count among numbered ones is refused; where most have no number they are taken in their order, and <see cref="Words"/> says so.</summary>
    public static FrameWalk Open(string path, FrameRate stills)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        FfmpegLoader.EnsureLoaded();
        if (ImageSequence.IsSequenceLocation(path) && !File.Exists(path))
        {
            var files = ImageSequence.Resolve(path);
            if (files.Count == 0)
                throw new MediaOpenException(MediaProblem.NoStream, $"no pictures in {path}");
            if (files.Count > MaxPictures)
                throw new MediaOpenException(MediaProblem.CannotOpen, string.Create(CultureInfo.InvariantCulture, $"{files.Count} pictures in {path}: {MaxPictures} are the most"));
            if (!stills.IsValid)
                throw new ArgumentOutOfRangeException(nameof(stills), stills, "a folder of stills needs its pictures a second");
            var (timed, numbered) = Timed(files, stills);
            return new FrameWalk(timed, numbered);
        }
        var input = MediaInput.Open(path, maxPixels: MostDecoded);
        StreamDecoder? decoder = null;
        try
        {
            var stream = input.BestStream(AVMediaType.AVMEDIA_TYPE_VIDEO);
            if (stream < 0)
                throw new MediaOpenException(MediaProblem.NoStream, $"{Path.GetFileName(path)} has no video stream");
            if (input.Stream(stream)->codecpar->width < 1)
                throw new MediaOpenException(MediaProblem.CannotOpen, $"{Path.GetFileName(path)} gives no size: it is damaged, or too large to read");
            decoder = StreamDecoder.Open(input.Stream(stream), new DecoderOptions { AllowHardware = false, MaxPixels = MostDecoded, TellDamage = true });
            return new FrameWalk(input, stream, decoder);
        }
        catch
        {
            decoder?.Dispose();
            input.Dispose();
            throw;
        }
    }

    /// <summary>The stills' times, and whether those are by their numbers. One name out of the count would else take the numbers from all.</summary>
    private static (List<(string, long)> Stills, bool Numbered) Timed(IReadOnlyList<string> files, FrameRate rate)
    {
        var numbers = files.Select(Number).ToList();
        if (2 * numbers.Count(n => n is null) >= files.Count)
            return ([.. files.Select((f, i) => (f, rate.TimeOf(i)))], false);
        for (var i = 0; i < files.Count; i++)
        {
            var name = Path.GetFileName(files[i]);
            var why = numbers[i] is null ? $"{name} has no number at its end"
                : i == 0 || numbers[i] > numbers[i - 1] ? null
                : numbers[i] == numbers[i - 1] ? $"{Path.GetFileName(files[i - 1])} and {name} have one number"
                : $"{name} comes after {Path.GetFileName(files[i - 1])} by its name and not by its number";
            if (why is not null)
                throw new MediaOpenException(MediaProblem.CannotOpen, $"{why}: take out what is not of the recording, or name its pictures as frame_000001.png");
        }
        return ([.. files.Select((f, i) => (f, rate.TimeOf(numbers[i]!.Value - numbers[0]!.Value)))], true);

        static long? Number(string file)
        {
            var name = Path.GetFileNameWithoutExtension(file.AsSpan());
            var digits = name.Length;
            while (digits > 0 && char.IsAsciiDigit(name[digits - 1]))
                digits--;
            return long.TryParse(name[digits..], NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n < int.MaxValue ? n : null;
        }
    }

    /// <summary>The next picture, or null at the end. <paramref name="into"/>, when it is just the picture's size, is filled and
    /// given back.</summary>
    public GreyPicture? Next(byte[]? into = null)
    {
        if (_done)
            return null;
        var picture = Count == MaxPictures ? Stop(string.Create(CultureInfo.InvariantCulture, $"{MaxPictures} pictures are the most: cut the recording"))
            : _stills is not null ? Still() : Decoded(into);
        if (picture is null)
            _done = true;
        else
            Count++;
        return picture;
    }

    /// <summary>One picture in this many is searched along every slope, the first one too. Those after it are read along the slopes it was
    /// read at, and searched too where that gives less: a camera stands still, and its tilt costs a search in every picture otherwise. The
    /// number is no machine's own, so a recording reads the same on any.</summary>
    public const int Block = 16;

    /// <summary>Every picture with what the reader reads in it, in their order; several are read at once. Without a
    /// <paramref name="turn"/> they are read as the file is marked.</summary>
    public IEnumerable<FrameCodePicture> Codes(int? turn = null)
    {
        var by = turn ?? Turn;
        if (by is not (0 or 90 or 180 or 270))
            throw new ArgumentOutOfRangeException(nameof(turn), turn, "a picture is turned by 0, 90, 180 or 270 degrees");
        return All();

        IEnumerable<FrameCodePicture> All()
        {
            if (Next() is not { } first)
                yield break;
            var readers = new ConcurrentBag<FrameCodeReader>();
            var searched = Read(first, null);
            yield return new FrameCodePicture(first.TimeNs, searched);
            var pictures = new GreyPicture?[Block];
            var readings = new FrameCodeReading[Block];
            while (true)
            {
                var n = 0;
                while (n < Block && Next(pictures[n]?.Grey) is { } picture)
                    pictures[n++] = picture;
                if (n == 0)
                    yield break;
                // The last of a full block is the next one searched, beside the pictures that follow the one before it.
                var like = searched;
                Parallel.For(0, n, Compute.Options, i => readings[i] = Read(pictures[i]!, i == Block - 1 ? null : like));
                if (n == Block && !pictures[Block - 1]!.Damaged)
                    searched = readings[Block - 1];
                for (var i = 0; i < n; i++)
                    yield return new FrameCodePicture(pictures[i]!.TimeNs, readings[i]);
            }

            FrameCodeReading Read(GreyPicture picture, FrameCodeReading? like)
            {
                if (!readers.TryTake(out var reader))
                    reader = new FrameCodeReader();
                if (picture.Damaged)
                {
                    readers.Add(reader);
                    var (across, down) = by is 90 or 270 ? (picture.Height, picture.Width) : (picture.Width, picture.Height);
                    return new FrameCodeReading(across, down, [], [new FrameCodeRefused(FrameCodeRefusal.Damaged, 0, down - 1, down, 0, across)]);
                }
                var reading = reader.Read(picture.Grey, picture.Width, picture.Height, 0, by, like);
                readers.Add(reader);
                return reading;
            }
        }
    }

    private GreyPicture? Stop(string why)
    {
        Stopped = why;
        return null;
    }

    private static bool TooLarge(int width, int height) =>
        width < 1 || height < 1 || width > FrameCodeReader.MaxSide || height > FrameCodeReader.MaxSide || (long)width * height > MaxPixels;

    private GreyPicture? Still()
    {
        if (Count == _stills!.Count)
            return null;
        var (path, at) = _stills[Count];
        StillImage still;
        try
        {
            still = StillImageReader.Read(path, MostDecoded, true);
        }
        catch (Exception ex) when (ex is MediaOpenException or FfmpegException)
        {
            var name = Path.GetFileName(path);
            return Stop(ex.Message.Contains(name, StringComparison.Ordinal) ? ex.Message : $"{name}: {ex.Message}");
        }
        return TooLarge(still.Width, still.Height)
            ? Stop(string.Create(CultureInfo.InvariantCulture, $"{Path.GetFileName(path)} is {still.Width} x {still.Height}: too large to read"))
            : new GreyPicture(at, still.Width, still.Height, still.Gray8);
    }

    /// <summary>The next picture in the order they are shown, once it is known whether it leans on a broken one.</summary>
    private GreyPicture? Decoded(byte[]? into)
    {
        while (_ready.Count == 0 && !_ended)
        {
            if (Taken(into) is not { } picture)
            {
                _ended = true;
                Release();
                continue;
            }
            into = null;
            if (picture.Damaged)
            {
                (_broken, _brokenAt) = (true, Math.Max(_brokenAt, _number));
                for (var i = 0; i < _held.Count; i++)
                    _held[i] = _held[i] with { Damaged = true };
            }
            else if (_key && _number > _brokenAt)
            {
                _broken = false;
            }
            _held.Add(picture with { Damaged = _broken });
            if (!_between || _held.Count > MostHeld)
                Release();
        }
        return _ready.TryDequeue(out var next) ? next : null;
    }

    private void Release()
    {
        foreach (var picture in _held)
            _ready.Enqueue(picture);
        _held.Clear();
    }

    /// <summary>Whether what the decoder was given is broken, which ends nothing: the pictures after the next key picture are good again.
    /// Any other failure is the decoder's end, and so is a decoder that does nothing else once the file is through.</summary>
    private bool Broken(int error)
    {
        if (error != ffmpeg.AVERROR_INVALIDDATA || (_drained && ++_failedAtEnd > MostHeld))
            return false;
        _failed++;
        (_broken, _brokenAt) = (true, _packets);
        return true;
    }

    private GreyPicture? Taken(byte[]? into)
    {
        while (true)
        {
            var got = ffmpeg.avcodec_receive_frame(_decoder!.Context, _frame);
            if (got >= 0)
                return Grey(into);
            if (got == ffmpeg.AVERROR_EOF)
                return Ended();
            if (got != FfmpegUtil.ErrorAgain && Broken(got))
                continue;
            if (got != FfmpegUtil.ErrorAgain)
                return Stop(string.Create(CultureInfo.InvariantCulture, $"{_decoder.Name} failed after picture {_taken}: {FfmpegUtil.ErrorText(got)}"));
            if (_drained)
                return Ended();
            var read = ffmpeg.av_read_frame(_input!.Format, _packet);
            if (read < 0 && read != ffmpeg.AVERROR_EOF)
                return Stop(string.Create(CultureInfo.InvariantCulture, $"the file cannot be read after picture {_taken}: {FfmpegUtil.ErrorText(read)}"));
            if (read < 0)
            {
                // Nothing more to give it: the decoder hands out the pictures it held back to put them in order.
                _drained = true;
                var asked = ffmpeg.avcodec_send_packet(_decoder.Context, null);
                if (asked < 0 && asked != ffmpeg.AVERROR_EOF)
                    return Stop($"{_decoder.Name} gave up at the file's end: {FfmpegUtil.ErrorText(asked)}");
                continue;
            }
            Reach();
            if (_packet->stream_index == _stream)
                _packet->opaque = (void*)(nint)(2 * ++_packets + ((_packet->flags & ffmpeg.AV_PKT_FLAG_CORRUPT) != 0 ? 1 : 0));
            var sent = _packet->stream_index == _stream ? ffmpeg.avcodec_send_packet(_decoder.Context, _packet) : 0;
            ffmpeg.av_packet_unref(_packet);
            // Every picture was taken out before this packet went in, so a decoder that is full is one that failed.
            if (sent < 0 && !Broken(sent))
                return Stop(string.Create(CultureInfo.InvariantCulture, $"{_decoder.Name} refused what follows picture {_taken}: {FfmpegUtil.ErrorText(sent)}"));
        }
    }

    /// <summary>Notes how far the container's own clock has come. A stream's packet that says no length ends where it starts, but for the
    /// video's, which stands for one of its pictures.</summary>
    private void Reach()
    {
        var stamp = _packet->pts != ffmpeg.AV_NOPTS_VALUE ? _packet->pts : _packet->dts;
        if (stamp == ffmpeg.AV_NOPTS_VALUE)
            return;
        var index = _packet->stream_index;
        var length = _packet->duration > 0 ? FfmpegUtil.ToNs(_packet->duration, _input!.Stream(index)->time_base) : index == _stream ? PictureNs() : 0;
        var end = FfmpegUtil.ToNs(stamp, _input!.Stream(index)->time_base) + length;
        _endNs = Math.Max(_endNs, end);
        if (index == _stream)
            _picturesEndNs = Math.Max(_picturesEndNs, end);
    }

    private long PictureNs()
    {
        var rate = _input!.FrameRate(_stream);
        return rate is { num: > 0, den: > 0 } ? FfmpegUtil.NsPerSecond * rate.den / rate.num : 0;
    }

    /// <summary>The recording's end. A container that counts more pictures than it gave (a clip trimmed without being encoded again, a
    /// decoder that let some go), or whose header says it lasts longer than it did (a recording cut off), was not seen whole, however well
    /// what it gave reads.</summary>
    private GreyPicture? Ended()
    {
        var why = new List<string>();
        if (_failed > 0)
            why.Add(string.Create(CultureInfo.InvariantCulture, $"the file is damaged: {_decoder!.Name} failed on it {(_failed == 1 ? "once" : $"{_failed} times")}"));
        var counted = _input!.Stream(_stream)->nb_frames;
        if (counted > _taken)
            why.Add(string.Create(CultureInfo.InvariantCulture, $"the file counts {counted} pictures and gave {_taken}"));
        // Only a header's own length is held against it: FFmpeg guesses one for a file without it.
        var format = _input.Format;
        if (_endNs != long.MinValue && format->duration > 0 && format->duration != ffmpeg.AV_NOPTS_VALUE
            && format->duration_estimation_method == AVDurationEstimationMethod.AVFMT_DURATION_FROM_STREAM)
        {
            var start = format->start_time != ffmpeg.AV_NOPTS_VALUE ? Math.Min(0, format->start_time) : 0;
            var (said, came) = (format->duration * 1000, _endNs - start * 1000);
            // Sound is stamped in blocks and may stop within one.
            if (said - came > 2 * PictureNs() + (format->nb_streams > 1 ? FfmpegUtil.NsPerSecond / 10 : FfmpegUtil.NsPerSecond / 1000))
                why.Add(string.Create(CultureInfo.InvariantCulture, $"the file says it lasts {said / 1e9:0.###} s and ended at {came / 1e9:0.###} s"));
        }
        else if (_input.ContainerName == "asf")
        {
            // FFmpeg takes the header's length back where the file is shorter than the header says.
            why.Add("the file does not hold the length its header says, or its header says none");
        }
        // Matroska's writers note each stream's own end. A picture is stamped to a millisecond there.
        if (why.Count == 0 && _picturesEndNs != long.MinValue && StreamEnd() is { } end && end - _picturesEndNs > PictureNs() / 2 + FfmpegUtil.NsPerSecond / 1000)
            why.Add(string.Create(CultureInfo.InvariantCulture, $"the file says its pictures end at {end / 1e9:0.###} s and they ended at {_picturesEndNs / 1e9:0.###} s"));
        return why.Count > 0 ? Stop(string.Join("; ", why)) : null;
    }

    /// <summary>Where the file says its pictures end; null when it does not.</summary>
    private long? StreamEnd()
    {
        var tag = ffmpeg.av_dict_get(_input!.Stream(_stream)->metadata, "DURATION", null, 0);
        // Nine digits of a second; a TimeSpan holds seven.
        return tag is not null && FfmpegUtil.Text(tag->value) is { Length: > 9 } said
            && TimeSpan.TryParseExact(said.AsSpan(0, Math.Min(16, said.Length)), @"hh\:mm\:ss\.FFFFFFF", CultureInfo.InvariantCulture, out var end) ? end.Ticks * 100 : null;
    }

    private GreyPicture? Grey(byte[]? into)
    {
        try
        {
            var (w, h) = (_frame->width, _frame->height);
            if (TooLarge(w, h))
                return Stop(string.Create(CultureInfo.InvariantCulture, $"picture {_taken + 1} is {w} x {h}: too large to read"));
            var grey = into?.Length == w * h ? into : new byte[w * h];
            var format = (AVPixelFormat)_frame->format;
            if (LumaIsGrey(format))
            {
                for (var y = 0; y < h; y++)
                    new ReadOnlySpan<byte>(_frame->data[0] + (long)y * _frame->linesize[0], w).CopyTo(grey.AsSpan(y * w, w));
            }
            else if (!Converted(format, w, h, grey))
            {
                return Stop($"no way from {FrameFormats.Name(format)} to grey");
            }
            _taken++;
            _number = (nint)_frame->opaque >> 1;
            _key = (_frame->flags & ffmpeg.AV_FRAME_FLAG_KEY) != 0;
            _between = _frame->pict_type == AVPictureType.AV_PICTURE_TYPE_B;
            return new GreyPicture(Time(), w, h, grey)
            {
                Damaged = _frame->decode_error_flags != 0 || (_frame->flags & ffmpeg.AV_FRAME_FLAG_CORRUPT) != 0 || ((nint)_frame->opaque & 1) != 0,
            };
        }
        finally
        {
            ffmpeg.av_frame_unref(_frame);
        }
    }

    /// <summary>Whether the format's first plane is its light in one byte a pixel.</summary>
    private static bool LumaIsGrey(AVPixelFormat format)
    {
        var d = ffmpeg.av_pix_fmt_desc_get(format);
        const ulong other = (ulong)(ffmpeg.AV_PIX_FMT_FLAG_RGB | ffmpeg.AV_PIX_FMT_FLAG_PAL | ffmpeg.AV_PIX_FMT_FLAG_HWACCEL | ffmpeg.AV_PIX_FMT_FLAG_BITSTREAM);
        return d is not null && (d->flags & other) == 0 && d->comp[0] is { plane: 0, step: 1, offset: 0, shift: 0, depth: 8 };
    }

    private bool Converted(AVPixelFormat format, int w, int h, byte[] grey)
    {
        _sws = ffmpeg.sws_getCachedContext(_sws, w, h, format, w, h, AVPixelFormat.AV_PIX_FMT_GRAY8, (int)SwsFlags.SWS_BICUBIC | (int)SwsFlags.SWS_ACCURATE_RND, null, null, null);
        if (_sws is null)
            return false;
        fixed (byte* to = grey)
        {
            var toData = new byte_ptrArray4 { [0] = to };
            var toStride = new int_array4 { [0] = w };
            var fromData = new byte_ptrArray4();
            var fromStride = new int_array4();
            for (uint i = 0; i < 4; i++)
            {
                fromData[i] = _frame->data[i];
                fromStride[i] = _frame->linesize[i];
            }
            return ffmpeg.sws_scale(_sws, fromData, fromStride, 0, h, toData, toStride) >= 0;
        }
    }

    /// <summary>The picture's time from the first one's. One without a stamp follows the last by the stream's own rate.</summary>
    private long Time()
    {
        var stamp = _frame->best_effort_timestamp;
        long at;
        if (stamp == ffmpeg.AV_NOPTS_VALUE)
        {
            at = _lastNs < 0 ? 0 : _lastNs + PictureNs();
        }
        else
        {
            if (_first == long.MinValue)
                _first = stamp;
            at = FfmpegUtil.ToNs(stamp - _first, _input!.Stream(_stream)->time_base);
        }
        _lastNs = at;
        return at;
    }

    public void Dispose()
    {
        _done = true;
        if (_frame is not null)
        {
            var f = _frame;
            ffmpeg.av_frame_free(&f);
            _frame = null;
        }
        if (_packet is not null)
        {
            var p = _packet;
            ffmpeg.av_packet_free(&p);
            _packet = null;
        }
        if (_sws is not null)
        {
            ffmpeg.sws_freeContext(_sws);
            _sws = null;
        }
        _decoder?.Dispose();
        _input?.Dispose();
    }
}
