using System.Globalization;

namespace PlayMap.Media.Tests.Audio;

/// <summary>The sounds that the tests of a break play, in a folder of their own. Those tests are in several classes because most of them wait for the system,
/// with dozens of connections over HTTP at each ask, and classes run beside one another: in one they took the longest of the whole suite.</summary>
public abstract class SoundBreaks : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("playmap-sound-break-");

    public void Dispose()
    {
        _folder.Delete(recursive: true);
        GC.SuppressFinalize(this);
    }

    protected string At(string name) => Path.Combine(_folder.FullName, name);

    /// <summary>So many seconds of a tone under noise, which no coder makes small.</summary>
    protected byte[] Sound(string name, int seconds)
    {
        TestMedia.Ensure();
        string[] tone = ["-f", "lavfi", "-i", string.Create(CultureInfo.InvariantCulture,
            $"aevalsrc=0.3*sin(2*PI*330*t)+0.2*(random(0)-0.5)|0.3*sin(2*PI*330*t)+0.2*(random(1)-0.5):s=48000:d={seconds}")];
        string[] picture = ["-f", "lavfi", "-i", string.Create(CultureInfo.InvariantCulture, $"testsrc2=s=320x180:r=25:d={seconds}")];
        TestMedia.Run(Path.GetExtension(name) switch
        {
            ".nut" => [.. picture, .. tone, "-c:v", "mjpeg", "-q:v", "5", "-c:a", "pcm_s16le", At("whole" + name)],
            ".ogv" => [.. picture, .. tone, "-c:v", "libtheora", "-b:v", "2M", "-c:a", "libvorbis", At("whole" + name)],
            ".ts" => [.. picture, .. tone, "-c:v", "mpeg2video", "-c:a", "mp2", At("whole" + name)],
            _ => [.. tone, At("whole" + name)],
        });
        return File.ReadAllBytes(At("whole" + name));
    }

    /// <summary>A file whose sound goes so far and no further, though it is as long as the whole one where <paramref name="zeros"/> fill it up.</summary>
    protected string Broken(string name, byte[] whole, double share, bool zeros)
    {
        var bytes = whole[..(int)(whole.Length * share)];
        if (zeros)
            Array.Resize(ref bytes, whole.Length);
        File.WriteAllBytes(At(name), bytes);
        return At(name);
    }

    /// <summary>How long it is until sound is heard, in seconds.</summary>
    private protected static double SilentFor(SoundEndTests.Player player)
    {
        var blocks = 0;
        while (player.Play(0.01) == 0)
            Assert.InRange(++blocks, 0, 3000);
        return blocks / 100.0;
    }
}
