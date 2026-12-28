using System.Collections.Immutable;
using PlayMap.Core.Model;
using PlayMap.Engine.VideoIo;
using PlayMap.Render.Passes;

namespace PlayMap.Engine.Packages;

/// <summary>One place of a show that names an item of the library: a title in a list, or a place that shows the item itself.</summary>
/// <param name="List">The list it is in, with <paramref name="Title"/>; null for a place that shows the item itself.</param>
internal readonly record struct ShowPlace(string Words, Playlist? List = null, PlaylistItem? Title = null);

/// <summary>Every place of a project that names an item of the library. A place a new kind of object adds belongs here, and beside it in what
/// preflight and the optimiser read.</summary>
internal static class ShowPlaces
{
    /// <summary>The project with each place's item as <paramref name="shows"/> answers it, by id. What nothing changed in is the same object, as
    /// the show's locks compare it. A title of a list that carries its item's name carries the new one's.</summary>
    public static Project With(Project project, Func<ShowPlace, string, string> shows)
    {
        SourceRef At(ShowPlace place, SourceRef source) =>
            source.Kind == SourceKind.Media && shows(place, source.Id) is var id && id != source.Id ? SourceRef.Media(id) : source;

        // What a send taps, what a fixture samples and what a live input falls back to are kept as text.
        string InText(ShowPlace place, string text) =>
            SourceRef.TryParse(text, out var source) && At(place, source) is var next && !ReferenceEquals(next, source) ? next.ToString() : text;

        var names = project.Media.DistinctBy(m => m.Id).ToDictionary(m => m.Id, m => m.Name, StringComparer.Ordinal);
        PlaylistItem InList(Playlist list, PlaylistItem title)
        {
            var next = At(new ShowPlace(list.Name, list, title), title.Source);
            if (ReferenceEquals(next, title.Source))
                return title;
            var named = title.Label == names.GetValueOrDefault(title.Source.Id) ? names.GetValueOrDefault(next.Id) : null;
            return title with { Source = next, Label = named ?? title.Label };
        }

        var playlists = Each(project.Playlists, l => Each(l.Items, i => InList(l, i)) is var items && items != l.Items ? l with { Items = items } : l);
        var canvases = Each(project.Canvases, c =>
            Each(c.Layers, l => At(new ShowPlace($"layer {c.Name}/{l.Name}"), l.Source) is var s && !ReferenceEquals(s, l.Source) ? l with { Source = s } : l)
                is var layers && layers != c.Layers ? c with { Layers = layers } : c);
        var outputs = Each(project.Outputs, o => At(new ShowPlace($"output {o.Name}"), o.Source) is var s && !ReferenceEquals(s, o.Source) ? o with { Source = s } : o);
        var surfaces = Each(project.Stage.Surfaces, f => At(new ShowPlace($"surface {f.Name}"), f.Content.Source) is var s && !ReferenceEquals(s, f.Content.Source)
            ? f with { Content = f.Content with { Source = s } } : f);
        var generators = Each(project.Generators, g =>
        {
            var inputs = g.Inputs;
            foreach (var (name, source) in g.Inputs)
                if (At(new ShowPlace($"generator {g.Name}"), source) is var s && !ReferenceEquals(s, source))
                    inputs = inputs.SetItem(name, s);
            return ReferenceEquals(inputs, g.Inputs) ? g : g with { Inputs = inputs };
        });
        var fixtures = Each(project.Leds.Fixtures, f => f.Space == LedSpace.Source && InText(new ShowPlace($"LED fixture {f.Name}"), f.SpaceId) is var s
            && s != f.SpaceId ? f with { SpaceId = s } : f);
        var sends = Each(project.Sends, x => SendShape.TryTap(x.Tap, out var kind, out _, out var tapped, out _) && kind == SendTapKind.Source && tapped is not null
            && At(new ShowPlace($"send {x.Name}"), tapped) is var s && !ReferenceEquals(s, tapped) ? x with { Tap = "source:" + s } : x);
        var panic = Each(project.Show.Panic, k => k.SafeLook is { } look
            && At(new ShowPlace($"the safe look of {project.FindOutput(k.OutputId)?.Name ?? k.OutputId}"), look) is var s && !ReferenceEquals(s, look) ? k with { SafeLook = s } : k);
        var media = Each(project.Media, m => m.Live is { } live && InText(new ShowPlace($"the fallback of {m.Name}"), live.Fallback) is var s
            && s != live.Fallback ? m with { Live = live with { Fallback = s } } : m);

        var stage = surfaces == project.Stage.Surfaces ? project.Stage : project.Stage with { Surfaces = surfaces };
        var leds = fixtures == project.Leds.Fixtures ? project.Leds : project.Leds with { Fixtures = fixtures };
        var show = panic == project.Show.Panic ? project.Show : project.Show with { Panic = panic };
        return project with
        {
            Playlists = playlists, Canvases = canvases, Outputs = outputs, Generators = generators, Sends = sends, Media = media,
            Stage = stage, Leds = leds, Show = show,
        };
    }

    private static ImmutableArray<T> Each<T>(ImmutableArray<T> all, Func<T, T> edit)
        where T : class
    {
        ImmutableArray<T>.Builder? next = null;
        for (var i = 0; i < all.Length; i++)
        {
            if (edit(all[i]) is var one && !ReferenceEquals(one, all[i]))
                (next ??= all.ToBuilder())[i] = one;
        }
        return next?.MoveToImmutable() ?? all;
    }
}
