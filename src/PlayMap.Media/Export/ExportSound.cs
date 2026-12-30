using System.Buffers.Binary;
using System.Collections.Immutable;
using PlayMap.Core.Export;
using PlayMap.Core.Time;
using PlayMap.Media.Audio;
using PlayMap.Media.Ffmpeg;

namespace PlayMap.Media.Export;

/// <summary>A run's sound as one WAV file, 24-bit stereo at 48 kHz, as long as the run's pictures: each item between its instants, from its
/// own place in its file, at its own volume, and silence where none sounds. Made a tenth of a second at a time, so its memory does not
/// hang on its length; past four gigabytes it is an RF64, whose sizes have 64 bits.</summary>
public static class ExportSound
{
    /// <summary>The header's bytes, whichever kind it is; the samples follow it to the file's end.</summary>
    public const int HeaderBytes = 80;

    public const int Rate = FfmpegAudioDecoder.SampleRate, Channels = FfmpegAudioDecoder.Channels, FrameBytes = Channels * 3;

    private const int Block = Rate / 10;

    /// <summary>The samples of a file's pictures, to the nearest.</summary>
    public static long Samples(FrameRate rate, long frames) =>
        (long)((2 * (Int128)frames * rate.Denominator * Rate + rate.Numerator) / (2 * (Int128)rate.Numerator));

    public static long Bytes(FrameRate rate, long frames) => HeaderBytes + Samples(rate, frames) * FrameBytes;

    /// <summary>Writes the file. What it cannot read it names by its file's name alone, and it answers what a person is told of the rest
    /// (<see cref="SoundSurvey"/>), "" for nothing.</summary>
    /// <param name="between">Called before each block: it may wait, and what it throws ends the writing.</param>
    public static string Write(string path, IEnumerable<RunSound> sounds, long samples, Action between)
    {
        ArgumentNullException.ThrowIfNull(sounds);
        ArgumentNullException.ThrowIfNull(between);
        ImmutableArray<RunSound> all = [.. sounds];
        // Before the first byte: what stops the file is said at once.
        var notes = all.Select(s => Survey(s, between)).Where(n => n.Length > 0).Distinct().ToList();
        using var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 16);
        file.Write(Header(samples * FrameBytes));
        var next = new Queue<RunSound>(all.OrderBy(s => s.FromNs));
        var mix = new float[Block * Channels];
        var bytes = new byte[Block * FrameBytes];
        Voice? voice = null;
        try
        {
            for (long at = 0; at < samples; at += Block)
            {
                between();
                var block = mix.AsSpan(0, (int)Math.Min(Block, samples - at) * Channels);
                block.Clear();
                while (true)
                {
                    if (voice is null && next.TryPeek(out var coming) && FfmpegAudioDecoder.NsToSample(coming.FromNs) < at + Block)
                        voice = new Voice(next.Dequeue());
                    if (voice is null || !voice.Into(block, at))
                        break;
                    voice.Dispose();
                    voice = null;
                }
                for (var i = 0; i < block.Length; i++)
                {
                    var value = (int)MathF.Round(Math.Clamp(block[i], -1f, 1f) * 8_388_607f);
                    (bytes[i * 3], bytes[i * 3 + 1], bytes[i * 3 + 2]) = ((byte)value, (byte)(value >> 8), (byte)(value >> 16));
                }
                file.Write(bytes, 0, block.Length * 3);
            }
        }
        finally
        {
            voice?.Dispose();
        }
        return string.Join("; ", notes);
    }

    private static string Survey(RunSound sound, Action between)
    {
        try
        {
            return SoundSurvey.Of(sound, between);
        }
        catch (Exception ex) when (ex is MediaOpenException or FfmpegException)
        {
            // Its own words have the folder in them.
            throw new InvalidDataException($"{Path.GetFileName(sound.File)} has no sound this node can read", ex);
        }
    }

    /// <summary>The header of a file of so many bytes of samples. The place RF64 keeps its sizes in is there in both, so the samples begin at
    /// the same byte.</summary>
    internal static byte[] Header(long data)
    {
        var header = new byte[HeaderBytes];
        var large = data + HeaderBytes - 8 > uint.MaxValue;
        void Word(int at, string word) => System.Text.Encoding.ASCII.GetBytes(word, header.AsSpan(at));
        void Four(int at, long value) => BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(at), large && value > uint.MaxValue - HeaderBytes ? uint.MaxValue : (uint)value);
        Word(0, large ? "RF64" : "RIFF");
        Four(4, data + HeaderBytes - 8);
        Word(8, "WAVE");
        Word(12, large ? "ds64" : "JUNK");
        Four(16, 28);
        if (large)
        {
            BinaryPrimitives.WriteInt64LittleEndian(header.AsSpan(20), data + HeaderBytes - 8);
            BinaryPrimitives.WriteInt64LittleEndian(header.AsSpan(28), data);
            BinaryPrimitives.WriteInt64LittleEndian(header.AsSpan(36), data / FrameBytes);
        }
        Word(48, "fmt ");
        Four(52, 16);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(56), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(58), Channels);
        Four(60, Rate);
        Four(64, Rate * FrameBytes);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(68), FrameBytes);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(70), 24);
        Word(72, "data");
        Four(76, data);
        return header;
    }

    /// <summary>One item's sound: its samples in the run and where in its file each comes from. Its pitch follows its rate, as on the air.</summary>
    private sealed class Voice : IDisposable
    {
        private readonly string _name;
        private readonly long _from, _until;
        private readonly double _rate;
        private readonly float _volume;
        private readonly FfmpegAudioDecoder _decoder;

        /// <summary>What was read and may be asked for again, from the file's sample <see cref="_heldFrom"/>, counted from the item's first.</summary>
        private float[] _held = new float[(Block * 2 + 8) * Channels];
        private long _heldFrom;
        private int _heldCount;

        public Voice(RunSound sound)
        {
            _name = Path.GetFileName(sound.File);
            (_from, _until) = (FfmpegAudioDecoder.NsToSample(sound.FromNs), FfmpegAudioDecoder.NsToSample(sound.UntilNs));
            (_rate, _volume) = (sound.Rate, (float)sound.Volume);
            try
            {
                _decoder = new FfmpegAudioDecoder(sound.File);
            }
            catch (Exception ex) when (ex is MediaOpenException or FfmpegException)
            {
                // Its own words have the folder in them.
                throw new InvalidDataException($"{_name} has no sound this node can read", ex);
            }
            _decoder.Seek(sound.MediaNs);
        }

        /// <summary>Writes its part of the run's samples from <paramref name="at"/>; true once the block goes past its end.</summary>
        public bool Into(Span<float> block, long at)
        {
            var (first, end) = (Math.Max(at, _from), Math.Min(at + block.Length / Channels, _until));
            if (first < end)
            {
                var place = (first - _from) * _rate;
                Hold((long)place - 1, (long)((end - 1 - _from) * _rate) + 3);
                for (var n = first; n < end; n++)
                {
                    place = (n - _from) * _rate;
                    var whole = (long)place;
                    var part = (float)(place - whole);
                    var i = (int)(whole - _heldFrom) * Channels;
                    var o = (int)(n - at) * Channels;
                    for (var c = 0; c < Channels; c++)
                        block[o + c] = _volume * (part == 0 ? _held[i + c] : Between(_held[i + c - Channels], _held[i + c], _held[i + c + Channels], _held[i + c + 2 * Channels], part));
                }
            }
            return _until < at + block.Length / Channels;
        }

        /// <summary>A cubic through four samples, between the middle two.</summary>
        private static float Between(float a, float b, float c, float d, float t) =>
            b + 0.5f * t * (c - a + t * (2 * a - 5 * b + 4 * c - d + t * (3 * (b - c) + d - a)));

        /// <summary>The file's samples from one place to before another; silence before its first and after its last.</summary>
        private void Hold(long from, long until)
        {
            var keep = (int)Math.Max(0, _heldFrom + _heldCount - from);
            var count = (int)(until - from);
            if (_held.Length < count * Channels)
                Array.Resize(ref _held, count * Channels);
            if (_heldCount == 0)
            {
                // The one place before the item's first sample is in no file.
                keep = (int)Math.Max(0, -from);
                _held.AsSpan(0, keep * Channels).Clear();
            }
            else
            {
                _held.AsSpan((_heldCount - keep) * Channels, keep * Channels).CopyTo(_held);
            }
            var room = _held.AsSpan(keep * Channels, (count - keep) * Channels);
            int read;
            try
            {
                read = _decoder.Read(room);
            }
            catch (FfmpegException ex)
            {
                throw new InvalidDataException($"{_name} has no sound this node can read", ex);
            }
            room[(read * Channels)..].Clear();
            (_heldFrom, _heldCount) = (from, count);
        }

        public void Dispose() => _decoder.Dispose();
    }
}
