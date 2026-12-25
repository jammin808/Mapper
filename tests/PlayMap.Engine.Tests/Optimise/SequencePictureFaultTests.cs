using Microsoft.Extensions.Logging.Abstractions;
using PlayMap.Core.Model;
using PlayMap.Core.Time;
using PlayMap.Engine.Host;
using PlayMap.Engine.Tests.Host;
using PlayMap.Media;
using PlayMap.Media.Sources;

namespace PlayMap.Engine.Tests.Optimise;

/// <summary>A picture of a playing sequence that cannot be read: the one before it holds, and the journal says it once, by the picture's name
/// and with no folder of the machine, however often the picture's turn comes.</summary>
public sealed class SequencePictureFaultTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("playmap-seqfault-");

    public void Dispose() => _dir.Delete(recursive: true);

    [Fact]
    public async Task APictureThatCannotBeReadIsSaidOnceByItsName()
    {
        FfmpegFactAttribute.UseDefaultLibraries();
        var folder = SequenceClips.Folder(_dir.FullName, "titles", "s_0001.png", "s_0002.png", "s_0003.png", "s_0004.png");
        var found = await MediaLibrary.ImportAsync(folder, new ContentHasher(new HashCache(Path.Combine(_dir.FullName, "import.json"))));
        var item = found.ToItem("md_titles");
        await using var engine = new EngineCore(EngineServices.ForTests(new ManualClock(5_000_000_000)), Project.CreateDefault("Show") with { Media = [item] });
        await using var media = new MediaBackend(new NodeHome(Path.Combine(_dir.FullName, "node")), NullLogger.Instance) { SweepsItself = false };
        media.Attach(engine);
        await File.WriteAllTextAsync(Path.Combine(folder, "s_0002.png"), "not a picture");

        string[] Said() => [.. engine.Journal.Recent(50).Where(r => r.Kind == "decode").Select(r => r.Text)];
        for (var opens = 0; opens < 2; opens++)
        {
            using var source = Assert.IsType<ImageSequenceSource>(media.Open(item));
            var rate = source.Rate;
            for (var turn = 0; turn < 3; turn++)
            {
                foreach (var frame in new long[] { 0, 2, 3 })
                {
                    var t = rate.TimeOf(frame);
                    source.Prepare(t, false, 1);
                    Assert.True(await Eventually.TrueAsync(() => source.IsReadyAt(t)), $"picture {frame} never came: {source.Health.Status}");
                }
                using var held = source.Acquire(rate.TimeOf(3));
                Assert.NotNull(held);
            }
        }
        Assert.Equal([item.Name + ": s_0002.png cannot be read — the picture before it is held in its place"], Said());
        Assert.Equal((false, "decode"), engine.Journal.Recent(50).Where(r => r.Kind == "decode").Select(r => (r.Ok, r.Kind)).Single());
        Assert.DoesNotContain(Said(), words => words.Contains(_dir.FullName, StringComparison.Ordinal));
    }
}
