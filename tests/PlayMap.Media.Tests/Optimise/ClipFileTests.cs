using System.Security.Cryptography;
using PlayMap.Core.Media.Hap;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Media.Optimise;

namespace PlayMap.Media.Tests.Optimise;

/// <summary>The file a clip's transcode writes, byte for byte: its frames, their times, its sound, its size and shape, its colour tags. The
/// numbers are of files written before the pieces round it were shared with image sequences, so a version made then and one made now are the
/// same media.</summary>
public sealed class ClipFileTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("playmap-clipfile-");

    public void Dispose() => _dir.Delete(recursive: true);

    /// <summary>A file's hash, the muxer's own version left out: that is the one thing in it another build of FFmpeg writes.</summary>
    private static string HashOf(string path)
    {
        var bytes = File.ReadAllBytes(path);
        for (var at = bytes.AsSpan().IndexOf("Lavf"u8); at >= 0;)
        {
            for (at += 4; at < bytes.Length && (char.IsAsciiDigit((char)bytes[at]) || bytes[at] == '.'); at++)
                bytes[at] = (byte)'x';
            var next = bytes.AsSpan(at).IndexOf("Lavf"u8);
            at = next < 0 ? -1 : at + next;
        }
        return Convert.ToHexStringLower(SHA256.HashData(bytes));
    }

    private static void IsTheFile(string hash, string path)
    {
        var made = HashOf(path);
        Assert.True(hash == made, $"the file is {made}, {new FileInfo(path).Length} bytes; it was {hash}");
    }

    [Fact]
    public void AClipWithAlphaAndSoundAtAFractionalRate()
    {
        const int w = 70, h = 42, frames = 9;
        var pictures = new byte[w * h * 4 * frames];
        for (var i = 0; i < pictures.Length; i++)
            pictures[i] = (byte)(i % 4 == 3 ? i / 11 : i / 4 % w * 3 + i / (w * h * 4) * 9 + i % 4 * 20);
        var sound = new byte[48000 * 4 * 3 / 10];
        for (var i = 0; i < sound.Length; i++)
            sound[i] = (byte)(i * 7 / 5);
        var (video, audio, source) = (In("v.raw"), In("a.raw"), In("clip.nut"));
        File.WriteAllBytes(video, pictures);
        File.WriteAllBytes(audio, sound);
        TestMedia.Run("-f", "rawvideo", "-pix_fmt", "rgba", "-s", "70x42", "-framerate", "30000/1001", "-i", video,
            "-f", "s16le", "-ar", "48000", "-ac", "2", "-i", audio, "-map", "0:v", "-map", "1:a", "-c", "copy", source);
        using var plain = new PlainHap(HapCodec.HapQAlpha);
        var output = In("clip.mov");
        var made = HapTranscode.Run(new HapTranscodeRequest(source, output, HapCodec.HapQAlpha), plain.Encode, null, null, CancellationToken.None);
        Assert.Equal((9L, 9L, 70, 42, "pcm_s16le copied", 3), (made.Frames, made.Parsed, made.Width, made.Height, made.Audio, made.Quality.Sampled));
        Assert.Equal(new VersionQuality(29, 22.85, 3, 266), made.Quality);
        IsTheFile("99e8cce6572b956fa3cec2eeadd8954c12698d3e36eff596f6eb5f452302f7b0", output);
    }

    [Fact]
    public void AClipWhosePixelsAreNotSquareWithItsColourTags()
    {
        var source = In("clip.mkv");
        TestMedia.Run("-f", "lavfi", "-i", "color=c=gray:s=64x36:r=25", "-frames:v", "5", "-vf", "setsar=4/3,format=yuv420p,setparams=color_primaries=bt709:color_trc=bt709:colorspace=bt709:range=tv",
            "-c:v", "ffv1", source);
        var output = In("clip.mov");
        using var plain = new PlainHap(HapCodec.Hap);
        var n = 0;
        // What is encoded is not the source's: a conversion from YUV may round another way on another machine.
        var made = HapTranscode.Run(new HapTranscodeRequest(source, output, HapCodec.Hap), (ReadOnlySpan<byte> rgba, int w, int h, ref byte[] packet) =>
        {
            var flat = new byte[rgba.Length];
            Array.Fill(flat, (byte)(100 + 10 * n++));
            return plain.Encode(flat, w, h, ref packet);
        }, null, null, CancellationToken.None);
        Assert.Equal((5L, 5L, 64, 36, "no audio"), (made.Frames, made.Parsed, made.Width, made.Height, made.Audio));
        IsTheFile("34feea25914d4dd879300ef16550102d70a7ba9805dcb7f922666b2dd6dbe611", output);
    }

    /// <summary>The colour under a clip's clear texels is nobody's to see: a rough one there costs the version nothing in its quality, which is
    /// of what is drawn and of the alpha. The same roughness where it is drawn still counts.</summary>
    [Theory]
    [InlineData(0, true)]
    [InlineData(255, false)]
    public void TheQualityIsOfWhatCanBeSeen(int alpha, bool kept)
    {
        const int w = 64, h = 32;
        var random = new Pcg32(7);
        var picture = new byte[w * h * 4];
        for (var i = 0; i < w * h; i++)
        {
            var drawn = i % w < w / 2;
            for (var c = 0; c < 3; c++)
                picture[i * 4 + c] = drawn ? (byte)120 : (byte)(random.NextUInt() >> 24);
            picture[i * 4 + 3] = drawn ? (byte)255 : (byte)alpha;
        }
        var (video, source) = (In("v.raw"), In("clip.nut"));
        File.WriteAllBytes(video, picture);
        TestMedia.Run("-f", "rawvideo", "-pix_fmt", "rgba", "-s", "64x32", "-framerate", "25", "-i", video, "-c", "copy", source);
        using var plain = new PlainHap(HapCodec.HapQAlpha);
        var made = HapTranscode.Run(new HapTranscodeRequest(source, In("clip.mov"), HapCodec.HapQAlpha), plain.Encode, null, null, CancellationToken.None);
        Assert.Equal((alpha, kept), (alpha, made.Quality.PsnrMin >= 30));
    }

    private string In(string name) => Path.Combine(_dir.FullName, name);
}
