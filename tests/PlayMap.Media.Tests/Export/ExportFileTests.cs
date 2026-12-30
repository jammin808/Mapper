using PlayMap.Core.Media.Hap;
using PlayMap.Core.Time;
using PlayMap.Media.Export;
using PlayMap.Media.Tests.Optimise;

namespace PlayMap.Media.Tests.Export;

/// <summary>One output's file: what goes in is what a player gets, each frame at its instant, and a file that is not is told from one that
/// is only soft. The encoder is a plain one on the CPU, whose bytes do not hang on a graphics driver.</summary>
public sealed class ExportFileTests : IDisposable
{
    private const int Width = 64, Height = 36, Frames = 75;

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("playmap-exportfile-");
    private readonly PlainHap _hap = new(HapCodec.HapQ);

    public void Dispose()
    {
        _hap.Dispose();
        _folder.Delete(recursive: true);
    }

    private string Mov => Path.Combine(_folder.FullName, "out.mov");

    /// <summary>One colour a frame, as the outputs are read: B, G, R, A.</summary>
    private static byte[] Flat(byte r, byte g, byte b)
    {
        var bgra = new byte[Width * Height * 4];
        for (var i = 0; i < bgra.Length; i += 4)
            (bgra[i], bgra[i + 1], bgra[i + 2], bgra[i + 3]) = (b, g, r, 255);
        return bgra;
    }

    private ExportFileResult Made(int frames, Over over, FrameRate rate)
    {
        var k = 0;
        using var file = new ExportFile(Mov, Width, Height, rate, Frames, (ReadOnlySpan<byte> rgba, int w, int h, ref byte[] packet) =>
        {
            var given = rgba.ToArray();
            var more = over(k++);
            for (var i = 0; i < given.Length; i++)
                given[i] = i % 4 == 3 ? given[i] : (byte)Math.Min(255, given[i] + more);
            return _hap.Encode(given, w, h, ref packet);
        });
        for (var i = 0; i < frames; i++)
            file.Write(Flat((byte)(60 + i), 90, 120));
        return file.Finish(() => { }, CancellationToken.None);
    }

    /// <summary>What the encoder adds to every colour of a frame: how wrong the file is.</summary>
    private delegate int Over(int frame);

    [Fact]
    public void AFrameIsAtItsInstantAndEveryOneIsCounted()
    {
        var made = Made(Frames, _ => 0, FrameRate.Fps2997);
        Assert.Equal((Frames, 3, ""), (made.Frames, made.Quality.Sampled, made.Note));
        Assert.Equal(Enumerable.Range(0, Frames).Select(k => FrameRate.Fps2997.TimeOf(k)), PictureTimes.Of(Mov));
    }

    [Fact]
    public void AFileShortOfAFrameIsRefused() =>
        Assert.Contains("74", Assert.Throws<InvalidDataException>(() => Made(Frames - 1, _ => 0, FrameRate.Fps25)).Message, StringComparison.Ordinal);

    /// <summary>Two frames in each other's place, neither of them one whose picture is looked at.</summary>
    [Fact]
    public void AFileWhoseFramesChangedPlacesIsRefused()
    {
        var other = Path.Combine(_folder.FullName, "other.mov");
        void Fill(ExportFile file, bool swapped)
        {
            for (var i = 0; i < Frames; i++)
                file.Write(Flat((byte)(60 + 2 * (swapped && i is (20 or 21) ? 41 - i : i)), 90, 120));
        }
        using (var file = new ExportFile(other, Width, Height, FrameRate.Fps25, Frames, _hap.Encode))
        {
            Fill(file, swapped: true);
            file.Finish(() => { }, CancellationToken.None);
        }
        using var asked = new ExportFile(Mov, Width, Height, FrameRate.Fps25, Frames, _hap.Encode) { Written = () => File.Move(other, Mov, overwrite: true) };
        Fill(asked, swapped: false);
        Assert.Contains("are not the ones it was given", Assert.Throws<InvalidDataException>(() => asked.Finish(() => { }, CancellationToken.None)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RedStaysRed()
    {
        using (var file = new ExportFile(Mov, Width, Height, FrameRate.Fps25, 2, _hap.Encode))
        {
            file.Write(Flat(220, 40, 10));
            file.Write(Flat(220, 40, 10));
            Assert.InRange(file.Finish(() => { }, CancellationToken.None).Quality.PsnrMin, 35, 100);
        }
        // A player's own reading of it: what the file is checked against was swapped by the writer.
        var raw = Path.Combine(_folder.FullName, "out.raw");
        TestMedia.Run("-i", Mov, "-frames:v", "1", "-f", "rawvideo", "-pix_fmt", "rgb24", raw);
        var rgb = File.ReadAllBytes(raw);
        Assert.Equal(Width * Height * 3, rgb.Length);
        Assert.True(rgb[0] > 200 && rgb[2] < 30, $"{rgb[0]} {rgb[1]} {rgb[2]}");
    }

    [Fact]
    public void ASoftPictureSaysWhereAndABrokenOneFails()
    {
        // The middle frame of 75 at 25 fps is 37, at 1.48 s.
        var soft = Made(Frames, k => k == 37 ? 10 : 0, FrameRate.Fps25);
        Assert.Equal("soft at 0:01 (27 dB)", soft.Note);
        Assert.InRange(soft.Quality.PsnrMin, 27, 28);
        Assert.Contains("0:01 (16 dB)", Assert.Throws<InvalidDataException>(() => Made(Frames, k => k == 37 ? 40 : 0, FrameRate.Fps25)).Message, StringComparison.Ordinal);
    }
}
