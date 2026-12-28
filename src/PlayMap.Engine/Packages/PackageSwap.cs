using System.Globalization;
using PlayMap.Core.Model;
using PlayMap.Engine.Playback;
using PlayMap.Engine.Rendering;

namespace PlayMap.Engine.Packages;

/// <summary>A show that shows one release of a package wherever it showed another of the same name: the same person at the same size, all of them
/// or none. The way back is the same with the older release. People are told by the package's word for them, never by name.</summary>
internal static class PackageSwap
{
    /// <summary>The most places or people that are named.</summary>
    private const int Named = 8;

    /// <param name="atOnce">Places that show an item itself may change with the edit; a list's title does not need it, for what a list has loaded
    /// stays.</param>
    /// <param name="same">Whether another release means the same person as <paramref name="to"/> by a word.</param>
    /// <returns>The project and what was done. Throws <see cref="EditRefusedException"/> with why nothing is.</returns>
    public static (Project Project, string Words) Of(Project project, MediaPackage to, bool atOnce, Func<MediaPackage, string, bool> same,
        PlaybackLanes lanes, long nowLeaderNs)
    {
        static (string, int, int) Title(PackageItem i) => (i.Person, i.Width, i.Height);
        var own = to.Items.Select(i => i.MediaId).ToHashSet(StringComparer.Ordinal);
        var others = project.Packages.Where(k => k.Name == to.Name && k.Id != to.Id).SelectMany(k => k.Items, (k, i) => (Release: k, Item: i))
            .ToLookup(x => x.Item.MediaId, StringComparer.Ordinal);
        var titles = to.Items.DistinctBy(Title).ToDictionary(Title, i => i.MediaId);
        // A title no release changed is one item in both, of the same person, and stays.
        bool Stays(string id) => others[id].All(x => titles.GetValueOrDefault(Title(x.Item)) == id);
        var library = project.Media.DistinctBy(m => m.Id).ToDictionary(m => m.Id, StringComparer.Ordinal);
        var made = new Dictionary<string, string>(StringComparer.Ordinal);
        var (missing, removed, unlike, unclear) = (new SortedSet<string>(StringComparer.Ordinal), new SortedSet<string>(StringComparer.Ordinal),
            new SortedSet<string>(StringComparer.Ordinal), new SortedSet<string>(StringComparer.Ordinal));
        var places = new List<ShowPlace>();
        var shown = false;

        string TitleFor(string id)
        {
            var there = others[id].Where(x => titles.ContainsKey(Title(x.Item))).ToList();
            var alike = there.Where(x => same(x.Release, x.Item.Person)).Select(x => titles[Title(x.Item)]).Distinct(StringComparer.Ordinal).ToList();
            if (there.Count == 0)
                missing.Add(string.Create(CultureInfo.InvariantCulture, $"{others[id].Last().Item.Person} at {others[id].Last().Item.Width} × {others[id].Last().Item.Height}"));
            else if (alike.Count == 0)
                unlike.Add(there[^1].Item.Person);
            else if (alike.Count > 1)
                unclear.UnionWith(there.Select(x => x.Item.Person));
            else if (!library.ContainsKey(alike[0]))
                removed.Add(there[^1].Item.Person);
            else
                return alike[0];
            return id;
        }

        var next = ShowPlaces.With(project, (place, id) =>
        {
            shown |= own.Contains(id);
            if (Stays(id))
                return id;
            places.Add(place);
            if (!made.ContainsKey(id))
                made.Add(id, TitleFor(id));
            return made[id];
        });

        var name = to.ShortWords;
        if (places.Count == 0)
            throw new EditRefusedException(shown ? $"{name} is what the show shows already" : $"the show shows no other release of {to.Name}");
        if (missing.Count > 0)
            throw new EditRefusedException($"{name} has no {Listed(missing)}, which the show shows — nothing was changed");
        if (removed.Count > 0)
            throw new EditRefusedException($"the {Listed(removed)} of {name} was removed from the library: PACKAGE IMPORT of it brings it back — nothing was changed");
        if (unlike.Count > 0)
            throw new EditRefusedException($"{Listed(unlike)} may be another person in {name}: the name beside a number is another, or cannot be read."
                + " Give people an id in the sheet, or say BY NUMBER if the list kept its order");
        if (unclear.Count > 0)
            throw new EditRefusedException($"one title is shown for {Listed(unclear)}, and {name} has more than one for them: change those places by hand");
        if (places.Where(p => p.List is null).ToList() is { Count: > 0 } direct && !atOnce)
            throw new EditRefusedException($"{Listed(direct.Select(p => p.Words))} would change at once, and {(direct.Count == 1 ? "is" : "are")} black until the new title has opened:"
                + " say NOW to do it, or show titles from a list");

        var stays = new List<string>();
        foreach (var list in project.Playlists)
        {
            if (lanes.Lane(list.Id) is not { IsIdle: false } lane)
                continue;
            bool Changes(string? item) => places.Exists(p => ReferenceEquals(p.List, list) && p.Title!.Id == item);
            if (Changes(lane.NextItemId) && lane.NextShowsAtNs - nowLeaderNs <= EngineSources.PrepareAheadNs)
                throw new EditRefusedException($"{list.Name} is about to show {Person(lane.NextSource)}: press again when it is on");
            // A chase loads the list's title again whenever the code moves, also the one on the air.
            if (lanes.GuardOf(list.Id) is { } chased && (Changes(lane.ItemId) || Changes(lane.NextItemId)))
                throw new EditRefusedException($"{chased}; a title it has loaded would change on the air");
            if (lane.Source.Kind == SourceKind.Media && !Stays(lane.Source.Id))
                stays.Add($"{list.Name} stays on release {others[lane.Source.Id].Last().Release.Release.ToString(CultureInfo.InvariantCulture)} of {Person(lane.Source)} until it is loaded again");
        }
        string Person(SourceRef source) => others[source.Id].Select(x => x.Item.Person).LastOrDefault() ?? "a title";

        var said = places.GroupBy(p => p.List?.Name ?? p.Words).Select(g => g.Count() == 1 ? g.Key : string.Create(CultureInfo.InvariantCulture, $"{g.Key} ({g.Count()})"));
        List<string> words = [string.Create(CultureInfo.InvariantCulture, $"{places.Count} {(places.Count == 1 ? "place shows" : "places show")} {name} now: {Listed(said)}"), .. stays];
        var slower = made.Where(m => library.GetValueOrDefault(m.Key)?.Versions is { IsEmpty: false } && library.GetValueOrDefault(m.Value) is { Versions.IsEmpty: true }).Select(m => m.Value).ToList();
        if (slower.Count > 0)
            words.Add("the titles before played from the GPU, and these do not yet: " + EngineCore.OptimiseLine(slower));
        var bound = project.Control.Bindings.Count(b => made.Keys.Any(id => b.Target.Contains(id, StringComparison.Ordinal)));
        if (bound > 0)
            words.Add(string.Create(CultureInfo.InvariantCulture, $"{bound} control {(bound == 1 ? "binding still names" : "bindings still name")} a title before in {(bound == 1 ? "its" : "their")} own line"));
        return (next, string.Join("; ", words));
    }

    private static string Listed(IEnumerable<string> words)
    {
        var all = words.ToList();
        return string.Join(", ", all.Take(Named)) + (all.Count > Named ? string.Create(CultureInfo.InvariantCulture, $" and {all.Count - Named} more") : "");
    }
}
