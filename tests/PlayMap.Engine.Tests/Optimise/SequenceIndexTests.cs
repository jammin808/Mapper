using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using PlayMap.Core.Model;
using PlayMap.Core.Time;
using PlayMap.Core.Wire;
using PlayMap.Engine.Host;
using PlayMap.Media;

namespace PlayMap.Engine.Tests.Optimise;

/// <summary>The node's own index of the show's folder: every clip and still is hashed, no picture a sequence of the project names, whatever
/// else the project's items hold, and the cache is written once for the whole pass.</summary>
public sealed class SequenceIndexTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("playmap-seqindex-");

    public void Dispose() => _dir.Delete(recursive: true);

    [Fact]
    public async Task TheShowsFolderIsIndexedWithoutItsSequencesPictures()
    {
        var show = Directory.CreateDirectory(Path.Combine(_dir.FullName, "show")).FullName;
        string[] kept = ["one.mov", "two.mov", "three.mp4", "logo.png"];
        foreach (var name in kept)
            await File.WriteAllTextAsync(Path.Combine(show, name), "the file " + name);
        var pictures = Directory.CreateDirectory(Path.Combine(show, "titles", "p0001")).FullName;
        for (var i = 0; i < 500; i++)
            await File.WriteAllTextAsync(Path.Combine(pictures, "s_" + i.ToString("D5", CultureInfo.InvariantCulture) + ".png"), i.ToString(CultureInfo.InvariantCulture));
        var item = new MediaItem("md_seq", "Titles", MediaKind.ImageSequence, "titles/p0001", ContentHasher.Prefix + new string('a', 64), 1, MediaInfo.Unknown, []);
        var project = Project.CreateDefault("Show") with
        {
            // An item whose location is no path, or a pattern no name fits, is that item's trouble alone.
            Media = [item with { Id = "md_wide", Location = "titles/s_%09999999999d.png" }, item with { Id = "md_none", Location = "ti\0tles" }, item],
        };

        await using var engine = new EngineCore(EngineServices.ForTests(new ManualClock(5_000_000_000)), project);
        Assert.True(WireGrammar.TryParse("PROJECT SAVE " + WireGrammar.Quote(Path.Combine(show, "show.playmap")), out var line, out _));
        var saved = await engine.HandleAsync(line, SessionInfo.Desk("t"), CancellationToken.None);
        Assert.True(saved.Ok, saved.Payload);

        await using var media = new MediaBackend(new NodeHome(Path.Combine(_dir.FullName, "node")), NullLogger.Instance);
        var indexed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        media.Changed += () => indexed.TrySetResult();
        media.Attach(engine);
        await indexed.Task.WaitAsync(TimeSpan.FromSeconds(60));

        Assert.Equal((kept.Length, 1L), (media.IndexedFiles, media.HashCacheSaves));
        foreach (var name in kept)
            Assert.Equal(name, media.Lookup(await ContentHasher.ComputeAsync(Path.Combine(show, name)))?.Name);
        Assert.Null(media.Lookup(await ContentHasher.ComputeAsync(Path.Combine(pictures, "s_00007.png"))));
    }
}
