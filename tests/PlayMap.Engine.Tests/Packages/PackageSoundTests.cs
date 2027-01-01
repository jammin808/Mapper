using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using PlayMap.Core.Model;
using PlayMap.Core.Wire;
using PlayMap.Engine.Host;
using PlayMap.Engine.Show;
using PlayMap.Engine.Tests.Host;
using PlayMap.Engine.Tests.Show;
using PlayMap.Media.Audio;
using PlayMap.Media.Packages;

namespace PlayMap.Engine.Tests.Packages;

/// <summary>Where the air finds an item's sound: the node's store, a delivery package, the item's own place, then the version the picture plays, as
/// a file of the show does. A package of today holds pictures alone, so the items with a sound in one are made here.</summary>
[Collection("render host")]
public sealed class PackageSoundTests : IAsyncLifetime, IAsyncDisposable
{
    private const string Elsewhere = "/the/other/machine/";
    private static readonly MediaInfo Sound = MediaInfo.Unknown with { DurationNs = 4_000_000_000, AudioCodec = "pcm_s16le", AudioChannels = 2, AudioRate = 48_000 };

    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("playmap-packagesound-");
    private MediaBackend _media = null!;
    private ShowRig? _rig;

    public Task InitializeAsync()
    {
        FfmpegFactAttribute.UseDefaultLibraries();
        _media = TitlePackages.Media(Path.Combine(_dir.FullName, "home"));
        return Task.CompletedTask;
    }

    Task IAsyncLifetime.DisposeAsync() => DisposeAsync().AsTask();

    public async ValueTask DisposeAsync()
    {
        if (_rig is not null)
            await _rig.DisposeAsync();
        await _media.DisposeAsync();
        _dir.DeleteClosed();
    }

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern string PathOf(AirAudio air, MediaItem media);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern string SoundFile(EngineCore engine, MediaItem media, string folder);

    /// <summary>A node with this library and a list of its items; its show's files are in the test's folder.</summary>
    /// <param name="backup">A hot backup with no project folder of its own, which keeps its primary's files there.</param>
    private ShowRig Start(ImmutableArray<MediaItem> library, bool backup = false)
    {
        var p = ShowRig.OneScreen();
        _rig = new ShowRig(p with { Media = library, Playlists = [List(library)] }, s => s with { Media = _media, ProjectFolder = backup ? null : _dir.FullName });
        if (backup)
            _rig.Engine.MirrorFilesFolder(_dir.FullName);
        _media.Attach(_rig.Engine);
        return _rig;
    }

    private static Playlist List(ImmutableArray<MediaItem> library) =>
        new("pl_show", "Show", [.. library.Select(m => PlaylistItem.For("it_" + m.Id, SourceRef.Media(m.Id), m.Name))], false, null);

    private static MediaItem Item(string id, string hash, string location) => new(id, id, MediaKind.Audio, location, hash, 1, Sound, []);

    private static MediaItem WithVersion(MediaItem item, string hash)
    {
        var recipe = Core.Media.Optimise.Recipe.For("hap", EncodeQuality.Show);
        return item with
        {
            Versions = [new MediaVersion("mv_" + item.Id, "hap", recipe.Canonical(), recipe.Key(item.ContentHash), hash, 1, Sound with { VideoCodec = "hap" }, new VersionQuality(40, 39, 3, 0), "hapenc/1", "0badc0de", 1)],
        };
    }

    private static string Hash(char digit) => "sha256:" + new string(digit, 64);

    private string Stills() => TitlePackages.MakeStills(Path.Combine(_dir.FullName, "stick"), 1, ("p0001", "Ada", 3), ("p0002", "Ben", 9));

    private StoredPackage Imported() =>
        _media.Packages.Import(Stills()) is { Package: { } package } ? package : throw new IOException("the test's own package was not taken in");

    [FfmpegTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheAirAndAFileFindASoundInTheSamePlace(bool backup)
    {
        var package = Imported();
        var (first, second) = (package.Manifest.Identities()[0], package.Manifest.Identities()[1]);
        var (inPackage, alsoStored) = (package.PlaceOf(package.Manifest.Outputs[0]), Path.Combine(_dir.FullName, "stored.wav"));
        var here = Path.Combine(_dir.FullName, "here.wav");
        foreach (var file in new[] { alsoStored, here })
            await File.WriteAllBytesAsync(file, "sound"u8.ToArray());
        _media.AddVerified(Hash('a'), alsoStored, "stored.wav");
        _media.AddVerified(second, alsoStored, "stored.wav");
        (string Case, MediaItem Item, string At)[] cases =
        [
            ("the store", Item("md_1", Hash('a'), "here.wav"), alsoStored),
            ("the store before a package", Item("md_2", second, "here.wav"), alsoStored),
            ("a package", Item("md_3", first, Elsewhere + "a.wav"), inPackage),
            ("a package before its own place", Item("md_4", first, "here.wav"), inPackage),
            ("its own place", Item("md_5", Hash('c'), here), here),
            ("beside the project", Item("md_6", "", "here.wav"), here),
            ("its own place before a version", WithVersion(Item("md_7", Hash('c'), "here.wav"), Hash('a')), here),
            ("a version in the store", WithVersion(Item("md_8", Hash('c'), Elsewhere + "a.wav"), Hash('a')), alsoStored),
            ("a version in a package", WithVersion(Item("md_9", Hash('c'), Elsewhere + "a.wav"), first), inPackage),
            ("nowhere", WithVersion(Item("md_10", Hash('c'), Elsewhere + "a.wav"), Hash('d')), Elsewhere + "a.wav"),
        ];
        var rig = Start([.. cases.Select(c => c.Item)], backup);
        await using var air = rig.Engine.StartAirAudio(AudioOut.OpenNull("a test's", rig.Clock));

        var folder = rig.Engine.ProjectFolderForFiles!;
        string Said(string name, string byAir, string inFile) => $"{name}: {byAir} | {inFile}".Replace(_dir.FullName, "", StringComparison.Ordinal);
        Assert.Equal(string.Join('\n', cases.Select(c => Said(c.Case, c.At, c.At))),
            string.Join('\n', cases.Select(c => Said(c.Case, PathOf(air, c.Item), SoundFile(rig.Engine, c.Item, folder)))));
    }

    /// <summary>A show made on another machine names a file there; the package on this one has the same bytes. The sound's bytes are laid where the
    /// package's picture is, for no package lists a sound.</summary>
    [FfmpegFact]
    public async Task ASoundThatOnlyAPackageHasIsHeard()
    {
        var package = Imported();
        File.Copy(AirAudioTests.Tone.Value, package.PlaceOf(package.Manifest.Outputs[0]), overwrite: true);
        var rig = Start([Item("md_clip", package.Manifest.Identities()[0], Elsewhere + "clip.mov")]);
        await using var air = rig.Engine.StartAirAudio(AudioOut.OpenLoopback(rig.Clock));
        await rig.Ok("PLAYLIST GO pl_show");
        Assert.True(await ShowRig.Eventually(() => air.ItemId is not null || air.Problem.Length > 0));
        Assert.Equal(("it_md_clip", ""), (air.ItemId, air.Problem));
        var buffer = new float[AudioOut.BlockFrames * FfmpegAudioDecoder.Channels];
        for (var i = 0; i < 20; i++)
        {
            rig.Advance(AudioOut.BlockFrames * 1000.0 / FfmpegAudioDecoder.SampleRate);
            air.Output.Render(buffer);
        }
        Assert.InRange(Math.Sqrt(buffer.Sum(x => x * (double)x) / buffer.Length), 0.35, 0.36);
    }

    /// <summary>A clip of a package whose sound begins half a second after its picture is silent until then.</summary>
    [FfmpegFact]
    public async Task APackagesClipWhoseSoundBeginsLateIsHeardWhereItBegins()
    {
        var package = Imported();
        File.Copy(await AirAudioTests.LateAsync(), package.PlaceOf(package.Manifest.Outputs[0]), overwrite: true);
        var rig = Start([Item("md_clip", package.Manifest.Identities()[0], Elsewhere + "clip.mov")]);
        await using var air = rig.Engine.StartAirAudio(AudioOut.OpenLoopback(rig.Clock));
        await rig.Ok("PLAYLIST GO pl_show");
        Assert.True(await ShowRig.Eventually(() => air.ItemId is not null || air.Problem.Length > 0));
        Assert.Equal(("it_md_clip", ""), (air.ItemId, air.Problem));
        var anchor = rig.Engine.Playback.Lane("pl_show")!.Clip.Anchor;
        var buffer = new float[AudioOut.BlockFrames * FfmpegAudioDecoder.Channels];
        double Level(long untilNs)
        {
            while (anchor.MediaAt(rig.Now) < untilNs)
            {
                rig.Advance(AudioOut.BlockFrames * 1000.0 / FfmpegAudioDecoder.SampleRate);
                air.Output.Render(buffer);
            }
            return Math.Sqrt(buffer.Sum(x => x * (double)x) / buffer.Length);
        }
        Assert.Equal(0, Level(470_000_000));
        Assert.InRange(Level(700_000_000), 0.35, 0.36);
    }

    /// <summary>A package whose file a hand has deleted takes no sound away: the clip's own file is heard.</summary>
    [Fact]
    public async Task ADeletedPackageLeavesTheClipsOwnFile()
    {
        var package = Imported();
        File.Delete(package.PlaceOf(package.Manifest.Outputs[0]));
        var rig = Start([Item("md_clip", package.Manifest.Identities()[0], AirAudioTests.Tone.Value)]);
        await using var air = rig.Engine.StartAirAudio(AudioOut.OpenNull("a test's", rig.Clock));
        await rig.Ok("PLAYLIST GO pl_show");
        Assert.True(await ShowRig.Eventually(() => air.ItemId is not null || air.Problem.Length > 0));
        Assert.Equal(("it_md_clip", ""), (air.ItemId, air.Problem));
    }

    /// <summary>What an import makes of a package's titles, pictures and stills, has no sound: on the air each is silent, and nothing is said to be
    /// wrong.</summary>
    [FfmpegTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATitleThatWasTakenInHasNoSoundAndNothingIsSaid(bool stills)
    {
        var rig = Start([]);
        await using var air = rig.Engine.StartAirAudio(AudioOut.OpenNull("a test's", rig.Clock));
        await rig.Ok("PACKAGE IMPORT " + WireGrammar.Quote(stills ? Stills() : TitlePackages.Make(Path.Combine(_dir.FullName, "stick"))));
        await rig.Engine.WhenPackaged.WaitAsync(TimeSpan.FromMinutes(5));
        Assert.True(rig.Engine.PackageImport is { State: "done" }, rig.Engine.PackageImport!.Words);
        var titles = rig.Engine.Store.Project.Media;
        Assert.Equal([0, 0], titles.Select(m => m.Info.AudioChannels));

        await rig.Engine.EditAsync(ShowRig.Desk, "the titles", p => p with { Playlists = [List(titles)] });
        await rig.Ok("PLAYLIST GO pl_show");
        rig.Advance(100);
        await rig.Ticked();
        Assert.Equal("it_" + titles[0].Id, rig.Engine.Playback.Lane("pl_show")!.ItemId);
        Assert.Equal((null, ""), (air.ItemId, air.Problem));
    }
}
