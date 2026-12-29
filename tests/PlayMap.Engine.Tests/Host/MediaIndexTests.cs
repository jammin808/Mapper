using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using PlayMap.Core.Model;
using PlayMap.Core.Time;
using PlayMap.Engine.Host;
using PlayMap.Media;

namespace PlayMap.Engine.Tests.Host;

/// <summary>The index of the files this node serves by hash, while the sweep goes through it and the pulls and the checks add to it.</summary>
public sealed class MediaIndexTests
{
    /// <summary>A sweep takes the files as they are at one instant: one that is added while it does so neither ends the sweep nor leaves it a
    /// row of nothing. The file's time moves as the test goes, so the sweeps find the entries made before gone and the index stays small,
    /// and a sweep is most of the time about to take it.</summary>
    [Fact]
    public async Task ASweepTakesTheIndexWholeWhileFilesAreAddedToIt()
    {
        const int files = 20_000;
        var dir = Directory.CreateTempSubdirectory("playmap-index-");
        await using var engine = new EngineCore(EngineServices.ForTests(new ManualClock(5_000_000_000)), Project.CreateDefault("Show"));
        var media = new MediaBackend(new NodeHome(Path.Combine(dir.FullName, "node")), NullLogger.Instance) { SweepsItself = false };
        try
        {
            media.Attach(engine);
            var clip = Path.Combine(dir.FullName, "clip.mov");
            await File.WriteAllTextAsync(clip, "a clip's bytes");
            var sweeps = Racers.Start(1, "sweeps", media.Sweep);
            var written = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            for (var i = 0; i < files && !sweeps.Faulted; i++)
            {
                if (i % 16 == 0)
                {
                    written = written.AddSeconds(1);
                    File.SetLastWriteTimeUtc(clip, written);
                }
                media.AddVerified(ContentHasher.Prefix + i.ToString("x64", CultureInfo.InvariantCulture), clip, "clip.mov");
            }
            sweeps.Stop();
            media.Sweep();
            Assert.Equal(clip, media.Lookup((files - 1).ToString("x64", CultureInfo.InvariantCulture))?.Path);
        }
        finally
        {
            await media.DisposeAsync();
            dir.DeleteClosed();
        }
    }
}
