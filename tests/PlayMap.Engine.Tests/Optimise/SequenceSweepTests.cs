using Microsoft.Extensions.Logging.Abstractions;
using PlayMap.Core.Model;
using PlayMap.Core.Time;
using PlayMap.Engine.Host;
using PlayMap.Engine.Tests.Host;
using PlayMap.Media;

namespace PlayMap.Engine.Tests.Optimise;

/// <summary>What the sweep sees of a sequence that was checked: a picture changed, taken away or put in is a sequence checked again, as a
/// clip whose file changed is; one nothing happened to is not. The test makes each sweep itself.</summary>
public sealed class SequenceSweepTests : IAsyncLifetime, IAsyncDisposable
{
    private static readonly string[] Pictures = ["s_0001.png", "s_0002.png", "s_0003.png", "s_0004.png"];

    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("playmap-seqsweep-");
    private readonly ManualClock _clock = new(5_000_000_000);
    private EngineCore _engine = null!;
    private MediaBackend _media = null!;
    private MediaItem _item = null!;
    private string _folder = "";

    public async Task InitializeAsync()
    {
        FfmpegFactAttribute.UseDefaultLibraries();
        _folder = SequenceClips.Folder(_dir.FullName, "titles", Pictures);
        var found = await MediaLibrary.ImportAsync(_folder, new ContentHasher(new HashCache(Path.Combine(_dir.FullName, "import.json"))));
        _item = found.ToItem("md_titles");
        _engine = new EngineCore(EngineServices.ForTests(_clock), Project.CreateDefault("Show") with { Media = [_item] });
        _media = Backend();
        _media.Attach(_engine);
        await CheckedAsync();
        Assert.Equal((true, true, "ready"), Now());
    }

    ValueTask IAsyncDisposable.DisposeAsync() => new(DisposeAsync());

    public async Task DisposeAsync()
    {
        if (!_dir.Exists)
            return;
        await _engine.DisposeAsync();
        await _media.DisposeAsync();
        _dir.Delete(recursive: true);
        _dir.Refresh();
    }

    private MediaBackend Backend() => new(new NodeHome(Path.Combine(_dir.FullName, "node")), NullLogger.Instance) { SweepsItself = false };

    private (bool Present, bool Verified, string Words) Now()
    {
        var r = _media.Readiness(_item);
        return (r.Present, r.Verified, r.Words);
    }

    private async Task CheckedAsync() =>
        Assert.True(await Eventually.TrueAsync(() => _media.Readiness(_item).Words != MediaBackend.Checking), "the check never ended");

    /// <summary>Two sweeps see the folder as it is now and settled, and the check they ask for ends.</summary>
    private async Task SweptAsync()
    {
        for (var i = 0; i < 2; i++)
        {
            _clock.AdvanceMs(MediaBackend.SweepEvery.TotalMilliseconds);
            _media.Sweep();
        }
        await CheckedAsync();
    }

    [Theory]
    [InlineData("changed")]
    [InlineData("taken away")]
    [InlineData("put in")]
    public async Task APictureThatIsNotAsItWasCheckedIsSeen(string what)
    {
        var third = Path.Combine(_folder, "s_0003.png");
        switch (what)
        {
            case "changed":
                SequenceClips.Picture(third, 251);
                File.SetLastWriteTimeUtc(third, File.GetLastWriteTimeUtc(third).AddSeconds(5));
                break;
            case "taken away":
                File.Delete(Path.Combine(_folder, "s_0004.png"));
                break;
            default:
                SequenceClips.Picture(Path.Combine(_folder, "s_0005.png"), 90);
                break;
        }
        await SweptAsync();
        Assert.Equal((true, false, "the file's bytes are not the ones the project names"), Now());
    }

    [Fact]
    public async Task PicturesPutBackAsTheyWereAreReadyAgain()
    {
        var last = Path.Combine(_folder, "s_0004.png");
        var aside = Path.Combine(_dir.FullName, "aside.png");
        File.Move(last, aside);
        await SweptAsync();
        Assert.False(Now().Verified);
        File.Move(aside, last);
        await SweptAsync();
        Assert.Equal((true, true, "ready"), Now());
    }

    [Fact]
    public async Task AFolderThatWentIsMissing()
    {
        Directory.Move(_folder, _folder + "-away");
        await SweptAsync();
        Assert.False(Now().Present);
        Directory.Move(_folder + "-away", _folder);
        await SweptAsync();
        Assert.Equal((true, true, "ready"), Now());
    }

    /// <summary>A folder being copied into is another at every look: it is read again once two looks in a row find it the same.</summary>
    [Fact]
    public async Task AFolderStillChangingIsNotReadAgainUntilItSettles()
    {
        for (byte n = 5; n < 9; n++)
        {
            SequenceClips.Picture(Path.Combine(_folder, $"s_{n:D4}.png"), n);
            _media.Sweep();
            Assert.Equal((true, true, "ready"), Now());
        }
        _media.Sweep();
        await CheckedAsync();
        Assert.False(Now().Verified);
    }

    /// <summary>However long a drive takes to list its folders, the sweep leaves it alone for fifty times as long.</summary>
    [Fact]
    public async Task TheFoldersAreLookedAtForAFiftiethOfTheTime()
    {
        var looks = 0;
        await using var slow = new MediaBackend(new NodeHome(Path.Combine(_dir.FullName, "slow")), NullLogger.Instance)
        {
            SweepsItself = false,
            LookAt = folder =>
            {
                Interlocked.Increment(ref looks);
                _clock.AdvanceMs(2_000);
                return PicturesStamp.Of(folder);
            },
        };
        slow.Attach(_engine);
        Assert.True(await Eventually.TrueAsync(() => slow.Readiness(_item).Verified), "the check never ended");
        Assert.Equal(1, looks);
        for (var s = 0; s < 1_020; s += 3)
        {
            slow.Sweep();
            _clock.AdvanceMs(3_000);
        }
        // 1 020 s of sweeps every 3 s: a look of 2 s, then 100 s of rest.
        Assert.InRange(looks - 1, 9, 11);
    }

    /// <summary>The stamp is of the names, sizes and times of the pictures alone, in whatever order they are listed, and opens none.</summary>
    [Fact]
    public void TheStampSaysWhatAFolderHolds()
    {
        var before = PicturesStamp.Of(_folder);
        Assert.Equal(Pictures.Length, before!.Value.Pictures);
        File.WriteAllText(Path.Combine(_folder, "notes.txt"), "no picture");
        File.WriteAllText(Path.Combine(_folder, "._s_0001.png"), "hidden");
        Assert.Equal(before, PicturesStamp.Of(_folder));
        Assert.Equal(before, PicturesStamp.Of(Path.Combine(_folder, "s_%04d.png")));
        File.Move(Path.Combine(_folder, "s_0004.png"), Path.Combine(_folder, "s_0005.png"));
        Assert.NotEqual(before, PicturesStamp.Of(_folder));
        Assert.Null(PicturesStamp.Of(Path.Combine(_dir.FullName, "nowhere")));
    }
}
