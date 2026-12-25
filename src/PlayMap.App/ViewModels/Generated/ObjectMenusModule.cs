using System.Collections.Immutable;
using System.Text.Json;
using PlayMap.App.Link;
using PlayMap.App.State;
using PlayMap.Core.Content;
using PlayMap.Core.Model;

namespace PlayMap.App.ViewModels.Generated;

/// <summary>The entries every object's menu gains from the round-2 packages, generated from what the node says it can do:
/// Add effect ▸ (FX KINDS) on outputs, surfaces, layers and canvases; Modulate ▸ (a generator's numbers × MOD SOURCES);
/// Bind ▸ (BIND LEARN for each of the object's own actions); Optimise ▸ on media, for an image sequence by the show's rules first,
/// which keep its alpha; Rate ▸ on an image sequence, whose pictures carry none; Use input ▸ (STATE.videoio.inputs) on surfaces.
/// Each is a catalogue verb line; an entry whose verb the node does not run hides. The same instances sit on the object's inspector
/// toolbar, so the menu and the toolbar never disagree. The lists are asked quietly once the node's verbs are known, and the entries
/// follow them.</summary>
public sealed class ObjectMenusModule : DeskModule
{
    /// <summary>The sources Modulate ▸ offers first (the beat clock and an LFO: pure, the same on every node); the node's
    /// own list follows when it answers MOD SOURCES.</summary>
    private static readonly ImmutableArray<(string Source, string Words)> PureSources =
        [("beat", "the beat's phase"), ("bar", "the bar's phase"), ("beat:pulse", "a pulse on each beat"), ("lfo:sine/4", "a sine every 4 s")];

    private static readonly ImmutableArray<(string Target, string Words)> OptimiseTargets =
        [("hap", "HAP"), ("hap-alpha", "HAP Alpha"), ("hap-q", "HAP Q"), ("hap-q-alpha", "HAP Q Alpha")];

    /// <summary>The rates Rate ▸ offers, as MEDIA RATE takes them; any other goes over the wire.</summary>
    private static readonly ImmutableArray<(string Rate, string Words)> Rates =
        [("24", "24"), ("25", "25"), ("30", "30"), ("50", "50"), ("60", "60"),
            ("24000/1001", "23.976 (24000/1001)"), ("30000/1001", "29.97 (30000/1001)"), ("60000/1001", "59.94 (60000/1001)")];

    /// <summary>An object's entries and what they were made from beyond the node's lists and its kind's own actions: a generator's
    /// kind (its numbers follow from it), and whether a library item is an image sequence that can be given a rate.</summary>
    private sealed record Entries(string? MadeFor, List<DeskAction> List);

    /// <summary>Objects whose entries are kept at most; past it they are made again as they are asked for.</summary>
    private const int MaxKept = 512;

    private readonly DeskSession _session;
    private readonly Dictionary<string, Entries> _entries = new(StringComparer.Ordinal);
    private ImmutableArray<(string Id, string Name)> _fxKinds = [];
    private ImmutableArray<(string Source, string Words)> _sources = PureSources;
    private ImmutableArray<(string Id, string Name)> _inputs = [];
    private Project? _project;
    private bool _asked;
    private bool _learning;

    public ObjectMenusModule(DeskSession session)
    {
        _session = session;
        session.VerbsUpdated += () =>
        {
            _asked = false;
            _ = AskAsync();
        };
    }

    /// <summary>The effect kinds the node answered FX KINDS with.</summary>
    public ImmutableArray<(string Id, string Name)> FxKinds => _fxKinds;

    /// <summary>A project push leaves every object's entries as they are (the same instances, so an open flyout keeps its anchor),
    /// except a generator whose kind changed: its numbers are another's, and its entries are made again; and a library item whose import
    /// landed as an image sequence.</summary>
    public override void OnProject(Project project)
    {
        _project = project;
        var stale = _entries.Where(e => e.Value.MadeFor is { } made && e.Key.IndexOf('|', StringComparison.Ordinal) is var cut
            && MadeFor(project, e.Key[..cut], e.Key[(cut + 1)..]) != made).Select(e => e.Key).ToList();
        if (stale.Count == 0)
            return;
        foreach (var key in stale)
            _entries.Remove(key);
        EntriesChanged?.Invoke();
    }

    public override void OnState(StateSnapshot state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!_asked)
            _ = AskAsync();
        _learning = state.Root.ValueKind == JsonValueKind.Object && state.Root.TryGetProperty("control", out var control)
            && control.ValueKind == JsonValueKind.Object && control.TryGetProperty("learning", out var learning) && learning.ValueKind == JsonValueKind.Object;
        var inputs = state.Section("videoio", ReadInputs);
        if (!inputs.SequenceEqual(_inputs))
        {
            _inputs = inputs;
            Rebuild();
        }
    }

    /// <summary>What an object is: a library item by the project holding it, whatever its id looks like; any other as it says itself.</summary>
    private string KindOf(IMenuTarget target) => _project?.FindMedia(target.Id) is null ? target.Kind : "media";

    private static string? MadeFor(Project? project, string id, string kind) => kind switch
    {
        "generator" => project?.FindGenerator(id)?.Kind,
        "media" => project?.FindMedia(id) is { } m ? (IsRated(m) ? "sequence" : "file") : null,
        _ => null,
    };

    /// <summary>An image sequence whose import landed: one that was refused has no pictures to give a rate.</summary>
    private static bool IsRated(MediaItem m) => m.Kind == MediaKind.ImageSequence && m.ContentHash.Length > 0;

    private static ImmutableArray<(string Id, string Name)> ReadInputs(JsonElement? videoio)
    {
        if (videoio is not { ValueKind: JsonValueKind.Object } v || !v.TryGetProperty("inputs", out var list) || list.ValueKind != JsonValueKind.Array)
            return [];
        return [.. list.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object && e.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String)
            .Select(e => (e.GetProperty("id").GetString()!, e.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString()! : e.GetProperty("id").GetString()!))];
    }

    /// <summary>Asks the node for its effect kinds and its modulation sources (quietly: a node without them answers ERR,
    /// and the entries stay empty, so they hide).</summary>
    private async Task AskAsync()
    {
        if (!_session.IsLive || _asked)
            return;
        _asked = true;
        ImmutableArray<(string Id, string Name)>? kinds = null;
        ImmutableArray<(string Source, string Words)>? sources = null;
        if (_session.Knows("FX KINDS"))
        {
            var reply = await _session.SendQuietAsync("FX KINDS");
            if (reply.Ok && TryArray(reply.Text, out var k))
                kinds = [.. k.Where(e => e.TryGetProperty("id", out _)).Select(e => (e.GetProperty("id").GetString() ?? "", e.TryGetProperty("name", out var n) ? n.GetString() ?? "" : ""))
                    .Where(x => x.Item1.Length > 0)];
        }
        if (_session.Knows("MOD SOURCES"))
        {
            var reply = await _session.SendQuietAsync("MOD SOURCES");
            if (reply.Ok && TryArray(reply.Text, out var s))
            {
                var named = s.Where(e => e.TryGetProperty("source", out _)).Select(e => (e.GetProperty("source").GetString() ?? "", e.TryGetProperty("words", out var w) ? w.GetString() ?? "" : ""))
                    .Where(x => x.Item1.Length > 0 && !x.Item1.StartsWith("audio:fft", StringComparison.Ordinal) && !x.Item1.StartsWith("audio:band", StringComparison.Ordinal));
                sources = [.. PureSources.Concat(named).DistinctBy(x => x.Item1)];
            }
        }
        // The replies may land on a worker: the lists change on the UI thread only, and the window re-reads its entries.
        _session.OnUi(() =>
        {
            if (kinds is { } kk)
                _fxKinds = kk;
            if (sources is { } ss)
                _sources = ss;
            Rebuild();
        });
    }

    private static bool TryArray(string text, out List<JsonElement> items)
    {
        items = [];
        if (!text.TrimStart().StartsWith('['))
            return false;
        try
        {
            using var doc = JsonDocument.Parse(text);
            items = [.. doc.RootElement.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object).Select(e => e.Clone())];
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Raised on the UI thread when the generated entries were made again (the window re-reads its toolbars).</summary>
    public event Action? EntriesChanged;

    /// <summary>The lists moved: every object's entries are made again on their next ask (menus rebuild as they open).</summary>
    private void Rebuild()
    {
        _entries.Clear();
        EntriesChanged?.Invoke();
    }

    /// <summary>The object's entries: the same instances on every ask, from every row and inspector that shows the object, while
    /// what they are made from stays (the node's lists, a generator's kind).</summary>
    public override IEnumerable<DeskAction> MenuExtras(IMenuTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var kind = KindOf(target);
        var key = target.Id + "|" + kind;
        var made = MadeFor(_project, target.Id, kind);
        if (_entries.TryGetValue(key, out var kept) && kept.MadeFor == made)
            return kept.List;
        if (_entries.Count >= MaxKept)
            _entries.Clear();
        var list = Build(target);
        _entries[key] = new Entries(made, list);
        return list;
    }

    private List<DeskAction> Build(IMenuTarget target)
    {
        var id = target.Id;
        var list = new List<DeskAction>();
        if (target.Kind is "output" or "surface" or "layer" or "canvas" && _fxKinds.Length > 0)
        {
            var fx = Menu("gen.fx", "Add effect", "fx");
            foreach (var (fxKind, name) in _fxKinds)
                fx.Children.Add(Entry("gen.fx." + fxKind, name.Length > 0 ? name : fxKind, () => $"FX ADD {id} {fxKind}"));
            list.Add(fx);
        }
        if (target.Kind == "generator" && _project?.FindGenerator(id) is { } gen && GeneratorCatalog.Find(gen.Kind) is { } kind
            && kind.Params.Any(p => p.Type is ParamType.Number or ParamType.Integer))
        {
            var mod = Menu("gen.mod", "Modulate", "modulation");
            foreach (var p in kind.Params.Where(p => p.Type is ParamType.Number or ParamType.Integer))
            {
                var param = Menu("gen.mod." + p.Name, Words(p.Name), "modulation");
                foreach (var (source, words) in _sources)
                    param.Children.Add(Entry("gen.mod." + p.Name + "." + source, source + (words.Length > 0 ? " — " + words : ""),
                        () => $"MOD BIND {id} {p.Name} {source}"));
                mod.Children.Add(param);
            }
            mod.Children.Add(Entry("gen.mod.hold", "Hold its numbers", () => $"MOD BYPASS TOGGLE {id}").Look(separator: true));
            mod.Children.Add(Entry("gen.mod.none", "Unbind every number", () => $"MOD UNBIND {id} ALL"));
            list.Add(mod);
        }
        if (KindOf(target) == "media")
        {
            if (_project?.FindMedia(id) is { } item && IsRated(item))
            {
                var rate = Menu("gen.rate", "Rate", "tempo");
                foreach (var (to, words) in Rates)
                    rate.Children.Add(Entry("gen.rate." + to, words, () => $"MEDIA RATE {id} {to}"));
                list.Add(rate);
            }
            var opt = Menu("gen.optimise", "Optimise", "optimise");
            if (_project?.FindMedia(id) is { } sequence && IsRated(sequence))
                opt.Children.Add(Entry("gen.optimise.rules", "As the rules say", () => $"MEDIA OPTIMISE {id}"));
            foreach (var (to, words) in OptimiseTargets)
                opt.Children.Add(Entry("gen.optimise." + to, words, () => $"MEDIA OPTIMISE {id} TO {to}"));
            opt.Children.Add(Entry("gen.optimise.versions", "Versions", () => $"MEDIA VERSIONS {id}").Look(separator: true));
            list.Add(opt);
        }
        if (target.Kind == "surface" && _inputs.Length > 0)
        {
            var use = Menu("gen.input", "Use input", "live");
            foreach (var (input, name) in _inputs)
                use.Children.Add(Entry("gen.input." + input, name, () => $"SURFACE SOURCE {id} live:{input}"));
            list.Add(use);
        }
        var own = target.MenuActions.Where(a => !a.HasChildren && a.Verb.Length > 0 && !a.Verb.StartsWith("BIND ", StringComparison.Ordinal)).ToList();
        if (own.Count > 0)
        {
            var bind = Menu("gen.bind", "Bind", "bind");
            foreach (var a in own)
                bind.Children.Add(Entry("gen.bind." + a.Id, a.Label, () => a.Verb.Length > 0 ? "BIND LEARN " + a.Verb : null));
            bind.Children.Add(Entry("gen.bind.off", "Stop learning", () => "BIND LEARN OFF").Look(separator: true));
            list.Add(bind);
        }
        return list;
    }

    /// <summary>Esc while a learn waits (STATE.control.learning): BIND LEARN OFF, before the overlays and PANIC; a stop the gate
    /// would refuse (armed) is not sent, and Esc goes on down the ladder.</summary>
    public override bool TryEscape()
    {
        if (!_learning || _session.GateWords("BIND LEARN OFF") is not null)
            return false;
        _session.Fire("BIND LEARN OFF");
        return true;
    }

    public override int EscapeOrder => Infrastructure.EscapeLadder.Learn;

    private static DeskAction Menu(string id, string label, string icon) => DeskAction.Local(id, label, () => { }).Look(icon, menuOnly: true);

    /// <summary>A generated entry sending its line (held to confirm, as every action is, when the line's row presses hold: Use input's
    /// SURFACE SOURCE).</summary>
    private DeskAction Entry(string id, string label, Func<string?> line) => DeskAction.Send(_session, id, label, line);

    private static string Words(string name) => ParamEditor.Words(name);
}
