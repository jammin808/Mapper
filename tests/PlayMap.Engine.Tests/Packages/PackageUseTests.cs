using System.Diagnostics;
using System.Runtime.InteropServices;
using PlayMap.Core.Media.Packages;
using PlayMap.Core.Model;
using PlayMap.Core.Playback;
using PlayMap.Core.Wire;
using PlayMap.Engine.Host;
using PlayMap.Engine.Playback;
using PlayMap.Engine.Rendering;
using PlayMap.Engine.Tests.Facade;
using PlayMap.Engine.Tests.Host;
using PlayMap.Media.Packages;
using Xunit.Abstractions;

namespace PlayMap.Engine.Tests.Packages;

/// <summary>PACKAGE USE on a node: the same people from another release, all or none, in one edit, and the same line back; what a list has loaded
/// stays as it is.</summary>
public sealed class PackageUseTests(ITestOutputHelper log) : IAsyncLifetime, IAsyncDisposable
{
    private const long Second = 1_000_000_000;
    private const string Playing = "pl_titles";

    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("playmap-packageuse-");
    private SiteRig _rig = null!;
    private MediaBackend _media = null!;

    public Task InitializeAsync()
    {
        FfmpegFactAttribute.UseDefaultLibraries();
        _media = TitlePackages.Media(Path.Combine(_dir.FullName, "home"));
        _rig = new SiteRig(null, s => s with { Media = _media });
        _media.Attach(_rig.Engine);
        return Task.CompletedTask;
    }

    Task IAsyncLifetime.DisposeAsync() => DisposeAsync().AsTask();

    public async ValueTask DisposeAsync()
    {
        await _rig.DisposeAsync();
        await _media.DisposeAsync();
        _dir.DeleteClosed();
    }

    private EngineCore Engine => _rig.Engine;

    private Project Show => Engine.Store.Project;

    private MediaPackage Three => Show.Packages[0];

    private MediaPackage Four => Show.Packages[1];

    private static string Of(MediaPackage release, string person) => release.Items.Single(i => i.Person == person).MediaId;

    private PlaylistPlayback Lane => Engine.Playback.Lane(Playing)!;

    private async Task Import(string folder)
    {
        await _rig.Ok("PACKAGE IMPORT " + WireGrammar.Quote(folder));
        await Engine.WhenPackaged.WaitAsync(TimeSpan.FromMinutes(1));
        Assert.True(Engine.PackageImport is { State: "done" }, Engine.PackageImport?.Words);
    }

    /// <summary>Releases 3 and 4 in the library, both titles of 4 drawn anew.</summary>
    private async Task Two(Action<string>? four = null)
    {
        await Import(TitlePackages.Make(Path.Combine(_dir.FullName, "r3")));
        var second = TitlePackages.Make(Path.Combine(_dir.FullName, "r4"), release: 4);
        TitlePackages.Redraw(second, TitlePackages.Second);
        TitlePackages.Redraw(second, TitlePackages.First);
        four?.Invoke(second);
        await Import(second);
        Assert.Equal((3, 4), (Three.Release, Four.Release));
    }

    private void Change(Func<Project, Project> edit) => Assert.True(Engine.Store.Apply("the test's show", edit).Changed);

    /// <summary>A list of ten seconds of a pattern and then the titles of release 3 of <paramref name="people"/>, each held at its end.</summary>
    private void List(params string[] people) => Change(p => p with
    {
        Playlists = [new Playlist(Playing, "Main",
        [
            PlaylistItem.For("it_wait", SourceRef.Generator(p.Generators[0].Id), "Wait") with { DurationNs = 10 * Second },
            .. people.Select((person, i) => PlaylistItem.For("it_" + i, SourceRef.Media(Of(p.Packages[0], person)), p.FindMedia(Of(p.Packages[0], person))!.Name) with { End = EndAction.Hold }),
        ], false, null)],
    });

    private string Shown(string item) => Show.FindPlaylist(Playing)!.Items.Find(item)!.Source.Id;

    private async Task<string> Use(MediaPackage release, string more = "", SessionInfo? session = null)
    {
        var reply = await _rig.Run($"PACKAGE USE {release.Id}{more}", session);
        Assert.True(reply.Ok, reply.Payload);
        Assert.DoesNotContain("Quill", reply.Effect, StringComparison.Ordinal);
        return reply.Effect!;
    }

    /// <summary>The line is refused with these words, and the show is what it was.</summary>
    private async Task No(string words, MediaPackage release, string more = "", SessionInfo? session = null)
    {
        var before = Show;
        Assert.Equal(words, await _rig.Refused($"PACKAGE USE {release.Id}{more}", session));
        Assert.Same(before, Show);
    }

    [FfmpegFact]
    public async Task AListShowsTheOtherReleaseAndTheOlderOneAgain()
    {
        await Two();
        List(TitlePackages.First, TitlePackages.Second, TitlePackages.First);
        var (before, revision) = (Show, Engine.Store.Current.Revision);
        Assert.Equal("3 places show Titles release 4 now: Main (3)", await Use(Four));
        Assert.Equal((Of(Four, TitlePackages.First), Of(Four, TitlePackages.Second), Of(Four, TitlePackages.First)), (Shown("it_0"), Shown("it_1"), Shown("it_2")));
        // A title that carries its item's name carries the new one's.
        Assert.Equal("Titles r4 p0001 64x36", Show.FindPlaylist(Playing)!.Items[1].Label);
        Assert.Equal(revision + 1, Engine.Store.Current.Revision);
        await No("Titles release 4 is what the show shows already", Four);

        Assert.Equal("3 places show Titles release 3 now: Main (3)", await Use(Three));
        Assert.Equal(ProjectJson.Serialize(before), ProjectJson.Serialize(Show));
        await _rig.Ok("UNDO");
        Assert.Equal(Of(Four, TitlePackages.First), Shown("it_0"));
        await _rig.Ok("UNDO");
        Assert.Same(before, Show);
    }

    public static TheoryData<string> Places() => [.. ShowPlacesTests.Direct.Keys];

    [FfmpegTheory]
    [MemberData(nameof(Places))]
    public async Task APlaceThatShowsATitleItselfNeedsNow(string place)
    {
        await Two();
        Change(p => ShowPlacesTests.Direct[place](p, Of(p.Packages[0], TitlePackages.First)));
        var before = ProjectJson.Serialize(Show);
        await No($"{place} would change at once, and is black until the new title has opened: say NOW to do it, or show titles from a list", Four);
        Assert.Equal($"1 place shows Titles release 4 now: {place}", await Use(Four, " NOW"));
        Assert.Equal(before.Replace($"\"media:{Of(Three, TitlePackages.First)}\"", $"\"media:{Of(Four, TitlePackages.First)}\"", StringComparison.Ordinal).Length, ProjectJson.Serialize(Show).Length);
        Assert.NotEqual(before, ProjectJson.Serialize(Show));
        await Use(Three, " NOW");
        Assert.Equal(before, ProjectJson.Serialize(Show));
    }

    [FfmpegFact]
    public async Task AReleaseWithoutSomebodyTheShowShowsIsRefusedWhole()
    {
        await Two(four => TitlePackages.LeaveOut(four, TitlePackages.Second));
        List(TitlePackages.First, TitlePackages.Second);
        await No("Titles release 4 has no id-1042 at 64 × 36, which the show shows — nothing was changed", Four);
        // A size it has not is no less missing than a person.
        Change(p => p with { Packages = p.Packages.Update(Three.Id, k => k with { Items = [k.Items[0] with { Width = 65 }, .. k.Items.Skip(1)] }) });
        await No("Titles release 4 has no id-1042 at 64 × 36, p0001 at 65 × 36, which the show shows — nothing was changed", Four);
    }

    [FfmpegFact]
    public async Task ATitleThatLeftTheLibraryIsNamed()
    {
        await Two();
        List(TitlePackages.First, TitlePackages.Second);
        await _rig.Ok("REMOVE " + Of(Four, TitlePackages.Second));
        await No("the id-1042 of Titles release 4 was removed from the library: PACKAGE IMPORT of it brings it back — nothing was changed", Four);
    }

    private const string AnotherNumber = "p0001 may be another person in Titles release 4: the name beside a number is another, or cannot be read."
        + " Give people an id in the sheet, or say BY NUMBER if the list kept its order";

    [FfmpegFact]
    public async Task ANumberWithAnotherNameIsAnotherPersonUnlessThePersonSaysNot()
    {
        await Two(four =>
        {
            TitlePackages.Rename(four, "Ada Quill", "Ada Quills");
            TitlePackages.Rename(four, "Bo Lark", "Bo Larke");
        });
        List(TitlePackages.First, TitlePackages.Second);
        await No(AnotherNumber, Four);
        await Use(Four, " BY NUMBER");
        Assert.Equal((Of(Four, TitlePackages.First), Of(Four, TitlePackages.Second)), (Shown("it_0"), Shown("it_1")));
    }

    /// <summary>Releases 3 and 4 of a package of stills in the library, of these people, and release 3's in a list.</summary>
    private async Task Stills((string Word, string Name, int Picture)[] three, (string Word, string Name, int Picture)[] four, params string[] shown)
    {
        await Import(TitlePackages.MakeStills(Path.Combine(_dir.FullName, "r3"), 3, three));
        await Import(TitlePackages.MakeStills(Path.Combine(_dir.FullName, "r4"), 4, four));
        List(shown);
    }

    private const string TwoNumbers = "p0001, p0003 may be another person in Stills release 4: the name beside a number is another, or cannot be read."
        + " Give people an id in the sheet, or say BY NUMBER if the list kept its order";

    /// <summary>Two people of one name: the row that was put in before them gives each number the other's name.</summary>
    [FfmpegFact]
    public async Task ANameThatTwoPeopleHaveIsNobodys()
    {
        await Stills([("p0001", "Ada Quill", 2), ("p0002", "John Smith", 3), ("p0003", "John Smith", 4)],
            [("p0001", "Ada Quills", 5), ("p0002", "Bea Finch", 6), ("p0003", "John Smith", 7), ("p0004", "John Smith", 8)], "p0001", "p0003");
        await No(TwoNumbers, Four);
        // It is theirs to say, as for any other number.
        await Use(Four, " BY NUMBER");
        Assert.Equal((Of(Four, "p0001"), Of(Four, "p0003")), (Shown("it_0"), Shown("it_1")));
    }

    /// <summary>A copied row whose name was mended: the picture that both people had is one of them's now.</summary>
    [FfmpegFact]
    public async Task AStillThatTwoPeopleHadIsEachOnesOwnTitle()
    {
        await Stills([("id-1", "Bo Lark", 2), ("id-2", "Bo Lark", 2)], [("id-1", "Ada Quill", 3), ("id-2", "Bo Lark", 2)], "id-1", "id-2");
        Assert.Equal(["Stills r3 id-1 64x36", "Stills r3 id-2 64x36", "Stills r4 id-1 64x36"], Show.Media.Select(m => m.Name));
        var before = Show;
        Assert.Equal("1 place shows Stills release 4 now: Main", await Use(Four));
        Assert.Equal((Of(Four, "id-1"), Of(Three, "id-2")), (Shown("it_0"), Shown("it_1")));
        Assert.Equal(Of(Three, "id-2"), Of(Four, "id-2"));
        await Use(Three);
        Assert.Equal(ProjectJson.Serialize(before), ProjectJson.Serialize(Show));
        // Taken in again, each is the item it is.
        await _rig.Ok("PACKAGE IMPORT " + WireGrammar.Quote(Path.Combine(_dir.FullName, "r3")));
        await Engine.WhenPackaged.WaitAsync(TimeSpan.FromMinutes(1));
        Assert.StartsWith($"{Three.Words} is here already", Engine.PackageImport!.Words, StringComparison.Ordinal);
    }

    /// <summary>Two names that stood the wrong way round are put right, and a third title is drawn anew.</summary>
    [FfmpegTheory]
    [InlineData("id-1", "id-2", "")]
    [InlineData("p0001", "p0002", " BY NUMBER")]
    public async Task AStillThatIsAnotherPersonsNowGoesWithThePerson(string one, string two, string more)
    {
        await Stills([(one, "Bo Lark", 2), (two, "Ada Quill", 3), ("id-9", "Cy Moss", 4)], [(one, "Ada Quill", 3), (two, "Bo Lark", 2), ("id-9", "Cy Moss", 5)], one, two, "id-9");
        var before = Show;
        Assert.Equal("3 places show Stills release 4 now: Main (3)", await Use(Four, more));
        Assert.Equal((Of(Four, one), Of(Four, two), Of(Four, "id-9")), (Shown("it_0"), Shown("it_1"), Shown("it_2")));
        var pictures = TitlePackages.Read(Path.Combine(_dir.FullName, "r4")).Identities();
        Assert.Equal(pictures.AsEnumerable(), Show.FindPlaylist(Playing)!.Items.Skip(1).Select(i => Show.FindMedia(i.Source.Id)!.ContentHash));
        await Use(Three, more);
        Assert.Equal(ProjectJson.Serialize(before), ProjectJson.Serialize(Show));
    }

    /// <summary>A show in which one item is two people's: nobody can tell whose a place meant, so nothing says that it is right.</summary>
    [FfmpegFact]
    public async Task AnItemThatIsTwoPeoplesInOneReleaseIsNotDecidedForThePerson()
    {
        await Stills([("id-1", "Bo Lark", 2), ("id-2", "Bo Lark", 2)], [("id-1", "Ada Quill", 3), ("id-2", "Bo Lark", 2)], "id-1", "id-2");
        Change(p => p with { Packages = p.Packages.Update(Three.Id, k => k with { Items = [k.Items[0] with { MediaId = k.Items[1].MediaId }, k.Items[1]] }) });
        List("id-1");
        await No("one title is shown for id-1, id-2, and Stills release 4 has more than one for them: change those places by hand", Four);
    }

    [FfmpegFact]
    public async Task ANumberWhoseNameNobodyCanReadIsRefused()
    {
        await Two();
        List(TitlePackages.First, TitlePackages.Second);
        TitlePackages.Spoil(Path.Combine(_media.Packages.Packages.Single(s => s.Manifest.Release == 3).Folder, PackageManifest.People));
        await No(AnotherNumber, Four);
        // An id is a person's own whoever is beside it.
        List(TitlePackages.Second);
        await Use(Four);
    }

    /// <summary>A title no release changed is one item, which was not redrawn for anybody else: it stays, whoever has the number now.</summary>
    [FfmpegFact]
    public async Task ATitleBothReleasesHaveStays()
    {
        await Import(TitlePackages.Make(Path.Combine(_dir.FullName, "r3")));
        var second = TitlePackages.Make(Path.Combine(_dir.FullName, "r4"), release: 4);
        TitlePackages.Redraw(second, TitlePackages.Second);
        TitlePackages.Rename(second, "Ada Quill", "Ada Quills");
        await Import(second);
        List(TitlePackages.First, TitlePackages.Second);
        Assert.Equal(Of(Three, TitlePackages.First), Of(Four, TitlePackages.First));
        Assert.Equal("1 place shows Titles release 4 now: Main", await Use(Four));
    }

    [FfmpegFact]
    public async Task FilesThatAreNotHereOrNotWholeAreRefused()
    {
        await Two();
        List(TitlePackages.First);
        var here = _media.Packages.Packages.Single(s => s.Manifest.Release == 4);
        var picture = Path.Combine("media", TitlePackages.Second, "64x36", TitlePackages.Second + "_64x36_00003.png");
        File.Delete(Path.Combine(here.Folder, picture));
        await No($"{Four.Words} is not whole on this machine: '{picture.Replace('\\', '/')}' is not there", Four);
        Directory.Delete(here.Folder, recursive: true);
        _media.Packages.ForgetGone();
        await No($"{Four.Words} is not on this machine: import it here", Four);
        await No("no package pk00000000 in the show — PACKAGE LIST names them", Four with { Id = "pk00000000" });
    }

    [FfmpegTheory]
    [InlineData("")]
    [InlineData(" LATER")]
    [InlineData(" BY")]
    [InlineData(" BY NAME")]
    [InlineData(" NOW NOW")]
    public async Task AWordThatIsNotOneOfItsOwnIsRefused(string more)
    {
        await Two();
        List(TitlePackages.First);
        var before = Show;
        Assert.Equal("PACKAGE USE <package> [NOW] [BY NUMBER]", await _rig.Refused("PACKAGE USE" + (more.Length > 0 ? " " + Four.Id : "") + more));
        Assert.Same(before, Show);
    }

    /// <summary>Shows the list through a node's own sources, whose opens end before they are asked again.</summary>
    private sealed class Screen(EngineCore engine, MediaBackend media) : IDisposable
    {
        private readonly EngineSources _sources = new(media, work: static a => a());
        private long _frame;

        /// <summary>The bytes of the picture that is shown now.</summary>
        public async Task<string> Picture()
        {
            var shown = "";
            Assert.True(await Eventually.TrueAsync(() =>
            {
                var now = engine.LeaderNowNs;
                _sources.BeginFrame(engine.Snapshot, ++_frame);
                _sources.Route(SourceRef.Playlist(Playing), now);
                using var lease = _sources.Acquire(SourceRef.Playlist(Playing), now);
                if (lease is null || engine.Snapshot.Playback.Playlists[Playing].At(now).Clip.PositionAt(now) - lease.PtsNs is < 0 or > 50_000_000)
                    return false;
                // Row by row: what a row's padding holds is not the picture's.
                var plane = lease.Planes[0];
                var row = Math.Min(plane.Stride, plane.Width * 4);
                var pixels = new byte[row * plane.Height];
                for (var y = 0; y < plane.Height; y++)
                    Marshal.Copy(plane.Data + (y * plane.Stride), pixels, y * row, row);
                shown = PackageManifest.HashOf(pixels);
                return true;
            }), "no picture");
            return shown;
        }

        public void Dispose() => _sources.Dispose();
    }

    [FfmpegTheory]
    [InlineData("GO", TransportState.Playing)]
    [InlineData("PAUSE", TransportState.Paused)]
    [InlineData("CUE", TransportState.Cued)]
    public async Task WhatAListHasLoadedKeepsItsPictureUntilItIsLoadedAgain(string how, TransportState state)
    {
        await Two();
        List(TitlePackages.Second);
        await _rig.Ok($"PLAYLIST {(how == "CUE" ? "CUE" : "GO")} {Playing} it_0");
        if (how == "PAUSE")
            await _rig.Ok("VIDEO PAUSE ON " + Playing);
        Assert.Equal(state, Lane.Clip.State);
        using var screen = new Screen(Engine, _media);
        var (before, picture) = (Lane, await screen.Picture());
        Assert.Equal("1 place shows Titles release 4 now: Main; Main stays on release 3 of id-1042 until it is loaded again", await Use(Four));
        Assert.Equal((before.Source, before.Clip), (Lane.Source, Lane.Clip));
        Assert.Equal(picture, await screen.Picture());
        // It is named for as long as it is there, also by a line that changes another place.
        List(TitlePackages.Second, TitlePackages.First);
        Assert.Equal("2 places show Titles release 4 now: Main (2); Main stays on release 3 of id-1042 until it is loaded again", await Use(Four));

        await _rig.Ok($"PLAYLIST {(how == "CUE" ? "CUE" : "GO")} {Playing} it_0");
        Assert.Equal(Of(Four, TitlePackages.Second), Lane.Source.Id);
        Assert.NotEqual(picture, await screen.Picture());
    }

    private async Task At(long leaderNs)
    {
        _rig.Clock.NowNs = leaderNs;
        Assert.True(await Eventually.TrueAsync(() => Engine.ShowTickedNs >= Engine.LeaderNowNs), "the lane did not tick");
    }

    [FfmpegFact]
    public async Task TheStepShowsTheNewRelease()
    {
        await Two();
        List(TitlePackages.Second);
        await _rig.Ok("PLAYLIST GO " + Playing);
        var step = Lane.SwitchAtLeaderNs;
        Assert.Equal("1 place shows Titles release 4 now: Main", await Use(Four));
        Assert.Equal((Of(Four, TitlePackages.Second), step), (Lane.NextSource.Id, Lane.SwitchAtLeaderNs));
        using var screen = new Screen(Engine, _media);
        await At(step);
        var picture = await screen.Picture();
        await _rig.Ok($"PLAYLIST CUE {Playing} it_0");
        Assert.Equal(picture, await screen.Picture());
        await Use(Three);
        await _rig.Ok($"PLAYLIST CUE {Playing} it_0");
        Assert.NotEqual(picture, await screen.Picture());
    }

    [FfmpegFact]
    public async Task ATitleThatIsBeingMadeReadyIsWaitedFor()
    {
        await Two();
        List(TitlePackages.Second);
        await _rig.Ok("PLAYLIST GO " + Playing);
        await At(Lane.SwitchAtLeaderNs - EngineSources.PrepareAheadNs);
        await No("Main is about to show id-1042: press again when it is on", Four);
        // A list whose next title is another's is not waited for.
        Change(p => p with { Playlists = p.Playlists.Update(Playing, l => l with { Items = l.Items.Insert(1, PlaylistItem.For("it_more", l.Items[0].Source, "More") with { DurationNs = Second }) }) });
        await At(Lane.SwitchAtLeaderNs);
        await Use(Four);
    }

    [FfmpegFact]
    public async Task AListThatFollowsTimecodeIsNotGivenAnotherTitleOnTheAir()
    {
        await Two();
        List(TitlePackages.Second, TitlePackages.First);
        await _rig.Ok($"PLAYLIST GO {Playing} it_0");
        Engine.Playback.Guard(Show.FindPlaylist(Playing)!, "Main chases LTC", Engine.LeaderNowNs);
        await No("Main chases LTC; a title it has loaded would change on the air", Four);
        Engine.Playback.Guard(Show.FindPlaylist(Playing)!, null, Engine.LeaderNowNs);
        await Use(Four);
    }

    [FfmpegFact]
    public async Task VersionsAndBindingsThatAreNotTheNewTitlesAreSaid()
    {
        await Two();
        List(TitlePackages.First, TitlePackages.Second);
        Change(p => p with
        {
            Media = p.Media.Update(Of(p.Packages[0], TitlePackages.First), m => m with { Versions = [new MediaVersion("mv_1", "hapq-alpha", "", "k", "sha256:" + new string('0', 64), 1, MediaInfo.Unknown, VersionQuality.None, "", "", 0)] }),
            Control = p.Control with { Bindings = [new ControlBinding("bd_1", "Key 1", "note:1", $"SURFACE SOURCE sf_1 media:{Of(p.Packages[0], TitlePackages.Second)}", ControlShape.Default, ControlFeedback.Default, true)] },
        });
        Assert.Equal($"2 places show Titles release 4 now: Main (2); the titles before played from the GPU, and these do not yet: MEDIA OPTIMISE {Of(Four, TitlePackages.First)};"
            + " 1 control binding still names a title before in its own line", await Use(Four));
    }

    [FfmpegFact]
    public async Task ABlindDraftIsRefusedAndAnArmedShowIsTheDesksToChange()
    {
        await Two();
        List(TitlePackages.First);
        await _rig.Ok("BLIND ON");
        await No("another release is not brought within a blind draft — BLIND COMMIT or BLIND DISCARD first", Four);
        await _rig.Ok("BLIND DISCARD");

        await _rig.Ok("SHOW ARM");
        var remote = new SessionInfo("w1", "wire", "10.0.0.9", false, "Remote desk", true);
        var before = Show;
        Assert.Contains("armed", await _rig.Refused("PACKAGE USE " + Four.Id, remote), StringComparison.OrdinalIgnoreCase);
        Assert.Same(before, Show);
        await Use(Four);
        await _rig.Ok("SHOW DISARM");
        await Use(Three, "", remote);
        Assert.Contains("Titles release 3", Engine.Journal.Recent(1)[0].Text, StringComparison.Ordinal);
    }

    /// <summary>How long a place that shows a title itself has no picture once the line is taken: what the papers say of NOW.</summary>
    [FfmpegFact]
    public async Task APlaceWithNowIsBlackUntilTheNewTitleHasOpened()
    {
        await Two();
        Change(p => ShowPlacesTests.Direct["output Left"](p, Of(p.Packages[0], TitlePackages.First)));
        var took = new List<double>();
        for (var i = 0; i < 6; i++)
        {
            using var sources = new EngineSources(_media);
            var frame = 0;
            bool Shows()
            {
                sources.BeginFrame(Engine.Snapshot, ++frame);
                using var lease = sources.Acquire(Show.FindOutput("op_left")!.Source, Engine.LeaderNowNs);
                return lease is not null;
            }
            Assert.True(await Eventually.TrueAsync(Shows));
            await Use(i % 2 == 0 ? Four : Three, " NOW");
            var began = Stopwatch.GetTimestamp();
            Assert.False(Shows());
            Assert.True(SpinWait.SpinUntil(Shows, TimeSpan.FromSeconds(30)));
            took.Add(Stopwatch.GetElapsedTime(began).TotalMilliseconds);
        }
        took.Sort();
        log.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"no picture for {took[0]:0.0} to {took[^1]:0.0} ms"));
    }
}

/// <summary>A theory that needs what <see cref="FfmpegFactAttribute"/> needs, and is skipped with the same words without it.</summary>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class FfmpegTheoryAttribute : TheoryAttribute
{
    public FfmpegTheoryAttribute() => Skip = new FfmpegFactAttribute().Skip;
}
