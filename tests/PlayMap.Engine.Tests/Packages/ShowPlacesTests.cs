using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Engine.Optimise;
using PlayMap.Engine.Packages;
using PlayMap.Engine.Show;

namespace PlayMap.Engine.Tests.Packages;

/// <summary>The walk over every place of a show that names an item of its library.</summary>
public sealed class ShowPlacesTests
{
    /// <summary>Each place that can show an item, by the words it is named by, and what puts an item there.</summary>
    internal static readonly IReadOnlyDictionary<string, Func<Project, string, Project>> Direct = new Dictionary<string, Func<Project, string, Project>>(StringComparer.Ordinal)
    {
        ["layer Test card/Title"] = (p, id) => p with { Canvases = p.Canvases.Update(p.Canvases[0].Id, c => c with
        {
            Name = "Test card",
            Layers = c.Layers.Add(new Layer("ly_title", "Title", SourceRef.Media(id), new RectD(0, 0, 64, 36), 1, LayerBlend.Normal, true)),
        }) },
        ["output Left"] = (p, id) => p with { Outputs = p.Outputs.Add(p.Outputs[0] with { Id = "op_left", Name = "Left", Mode = OutputMode.Source, Source = SourceRef.Media(id) }) },
        ["surface Arch"] = (p, id) => p.WithStage(s => s with
        {
            Surfaces = [new Surface("sf_arch", "Arch", "", Transform3.Identity, [], SurfaceContent.Empty with { Source = SourceRef.Media(id) }, 1, [], true, false, "#3AA0FF", [])],
        }),
        ["generator Smoke"] = (p, id) => p with
        {
            Generators = p.Generators.Update(p.Generators[0].Id, g => g with { Name = "Smoke", Inputs = g.Inputs.SetItem("picture", SourceRef.Media(id)) }),
        },
        ["LED fixture Strip"] = (p, id) => p with { Leds = p.Leds with { Fixtures = [new LedFixture("lf_strip", "Strip", "builtin:rgb", LedSpace.Source, "media:" + id, Transform3.Identity,
            new LedLayout(LedShape.Line, 10, 1, new Vec3d(1, 0, 0), LedStart.TopLeft, false, false, []), null, LedSampling.Point, 1, LedColor.Neutral, true, false, false, "#FF8800", [])] } },
        ["send Overflow"] = (p, id) => p with { Sends = [new VideoSend("sn_over", "Overflow", SendProtocol.Omt, "source:media:" + id, 0, 0, 0, SendFormat.Auto, true)] },
        ["the safe look of Output 1"] = (p, id) => p with
        {
            Outputs = p.Outputs.Update(p.Outputs[0].Id, o => o with { Name = "Output 1" }),
            Show = p.Show with { Panic = [new OutputPanicPlan(p.Outputs[0].Id, PanicOutcome.Safe, 0, SourceRef.Media(id))] },
        },
        ["the fallback of Camera"] = (p, id) => p with
        {
            Media = p.Media.Add(new MediaItem("md_camera", "Camera", MediaKind.Stream, "omt://camera", "", 0, MediaInfo.Unknown, [])
            {
                Live = LiveSettings.Default with { OnLoss = LiveLoss.Fallback, Fallback = "media:" + id },
            }),
            Outputs = p.Outputs.Add(p.Outputs[0] with { Id = "op_camera", Name = "Camera", Mode = OutputMode.Source, Source = SourceRef.Media("md_camera") }),
        },
    };

    private static readonly string[] s_shown = [.. Enumerable.Range(0, Direct.Count + 1).Select(i => $"md_{i:00000000}")];

    /// <summary>A show with an item of its own in every place, the last one in a list.</summary>
    private static Project Everywhere()
    {
        var p = Project.CreateDefault("Everywhere");
        p = p with { Playlists = [new Playlist("pl_titles", "Titles", [PlaylistItem.For("it_1", SourceRef.Media(s_shown[^1]), "One")], false, null)] };
        return Direct.Values.Zip(s_shown).Aggregate(p, (made, place) => place.First(made, place.Second));
    }

    [Fact]
    public void EveryPlaceIsVisitedOnceAndNamed()
    {
        var seen = new List<(string Words, string Id)>();
        var show = Everywhere();
        var same = ShowPlaces.With(show, (place, id) =>
        {
            if (id != "md_camera")
                seen.Add((place.Words, id));
            Assert.Equal(place.List is null, place.Title is null);
            return id;
        });
        Assert.Equal([.. Direct.Keys.Zip(s_shown), ("Titles", s_shown[^1])], seen.OrderBy(s => s.Id, StringComparer.Ordinal));
        // A lock compares what it holds by its object: a walk that changes nothing makes none.
        Assert.Equal(show, same);
    }

    /// <summary>What a preflight or the optimiser takes for used and this walk does not know would be left on the older release.</summary>
    [Fact]
    public void WhatTheOtherReadersKnowAsUsedIsVisited()
    {
        var show = Everywhere();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        ShowPlaces.With(show, (_, id) =>
        {
            seen.Add(id);
            return id;
        });
        Assert.Subset(seen, MediaCheck.UsedMedia(show));
        Assert.Subset(seen, ShowMedia.Of(show).ToHashSet(StringComparer.Ordinal));
        Assert.Subset(MediaCheck.UsedMedia(show).Union(ShowMedia.Of(show)).ToHashSet(StringComparer.Ordinal), seen);
    }

    [Fact]
    public void EachPlaceShowsWhatItIsGivenAndTheRestIsTheSameObject()
    {
        var show = Everywhere();
        foreach (var id in s_shown)
        {
            var next = ShowPlaces.With(show, (_, was) => was == id ? "md_anew0000" : was);
            var seen = new List<string>();
            ShowPlaces.With(next, (_, was) =>
            {
                seen.Add(was);
                return was;
            });
            Assert.Contains("md_anew0000", seen);
            Assert.DoesNotContain(id, seen);
            bool[] moved =
            [
                next.Playlists != show.Playlists, next.Canvases != show.Canvases, next.Outputs != show.Outputs, !ReferenceEquals(next.Stage, show.Stage), next.Generators != show.Generators,
                !ReferenceEquals(next.Leds, show.Leds), next.Sends != show.Sends, !ReferenceEquals(next.Show, show.Show), next.Media != show.Media,
            ];
            Assert.Single(moved, true);
            Assert.Equal(ProjectJson.Serialize(show), ProjectJson.Serialize(ShowPlaces.With(next, (_, was) => was == "md_anew0000" ? id : was)));
        }
    }
}
