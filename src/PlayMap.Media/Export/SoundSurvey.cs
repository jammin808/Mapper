using System.Globalization;
using PlayMap.Core.Export;
using PlayMap.Media.Audio;

namespace PlayMap.Media.Export;

/// <summary>What a sound's file is like where an item plays it, read before a file is made of it by the decoder that both the file and the air are
/// made with. The air goes on past what cannot be read, so an audience is spared a stop; an export says it.</summary>
internal static class SoundSurvey
{
    private const long Ms = 1_000_000;

    /// <summary>What a file may lose, or lack at its end, before a word is said of it: under these no ear misses it.</summary>
    private const long LostNs = 100 * Ms, ShortNs = 250 * Ms;

    private const int Block = FfmpegAudioDecoder.SampleRate / 10;

    /// <summary>What a person is told of the item's sound ("" for nothing): that it ends before its item, has a hole, or begins before its
    /// picture. Throws where part of it cannot be read.</summary>
    public static string Of(RunSound sound, Action between)
    {
        var name = Path.GetFileName(sound.File);
        var untilNs = sound.MediaNs + (long)((sound.UntilNs - sound.FromNs) * sound.Rate);
        var until = FfmpegAudioDecoder.NsToSample(untilNs);
        using var decoder = new FfmpegAudioDecoder(sound.File, until);
        decoder.Seek(sound.MediaNs);
        for (var more = true; more;)
        {
            between();
            more = decoder.PositionSamples < until && decoder.Skip(Math.Min(Block, until - decoder.PositionSamples)) > 0;
            // Asked after the read that gave nothing too: it is the one that went through what cannot be read up to the file's end.
            if (decoder.Broken is { Ns: >= LostNs } broken)
                throw Damaged(name, broken.FromNs);
        }
        var early = decoder.PositionNs < untilNs - ShortNs;
        if (early && decoder.Problem.Length > 0)
            throw Damaged(name, decoder.PositionNs);
        var hole = FfmpegAudioDecoder.SampleToNs(decoder.Hole.Until - decoder.Hole.From);
        return early && !decoder.HasPicture ? $"{name} ends at {SoundPlace.At(decoder.PositionNs)}, before its item does"
            : hole >= LostNs ? string.Create(CultureInfo.InvariantCulture, $"{name}'s sound has a hole of {hole / 1e9:0.0} s at {SoundPlace.At(FfmpegAudioDecoder.SampleToNs(decoder.Hole.From))}: it is silent there")
            : sound.MediaNs == 0 && decoder.BeforeNs > LostNs ? string.Create(CultureInfo.InvariantCulture, $"{name}'s sound begins {decoder.BeforeNs / 1e9:0.0} s before its picture: that much of it is not heard")
            : "";
    }

    private static InvalidDataException Damaged(string name, long atNs) =>
        new($"{name}'s sound cannot be read from {SoundPlace.At(atNs)} on: replace the file, or set its item's volume to 0");
}
