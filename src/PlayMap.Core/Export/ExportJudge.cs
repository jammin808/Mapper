using System.Collections.Frozen;
using System.Collections.Immutable;
using PlayMap.Core.Content;
using PlayMap.Core.Effects;
using PlayMap.Core.Model;
using PlayMap.Core.Modulation;
using PlayMap.Core.Wire;

namespace PlayMap.Core.Export;

/// <summary>Whether a file holds what the air shows: it does, it does with a difference that is said, or it is left out.</summary>
public enum ExportVerdict { In, Word, Out }

/// <summary>One thing an output's picture comes from, and what a file has of it.</summary>
/// <param name="Picture">A picture of the output's own, black in the file when it is out; an effect, a binding and what a generator reads
/// are not.</param>
public sealed record ExportLeaf(string Id, string Name, bool Picture, ExportVerdict Verdict, string Words);

/// <summary>What an output's file has of the output.</summary>
/// <param name="Refused">Why there is no file at all; "" when there is one.</param>
/// <param name="Plays">It shows a playlist of the run.</param>
/// <param name="Moves">Something in the file is another picture from one frame to the next.</param>
public sealed record ExportOutput(Output Output, string Refused, ImmutableArray<ExportLeaf> Leaves, bool Plays, bool Moves)
{
    /// <summary>What its picture has written in it that is only a name or a mark to all else: the name of the output or the canvas a test card is on, a
    /// projector's colour.</summary>
    public ImmutableArray<string> Written { get; init; } = [];
}

/// <summary>What of an output can be exported, read from the project alone. It walks what the render draws, and fails closed: a kind it does
/// not know is out, by name.</summary>
public static class ExportJudge
{
    /// <summary>Said of a run whose items have sound.</summary>
    public const string OwnLevels = "the grand master on sound: a file has each item at its own volume";

    private const string ClockWords = "starts its clock with the run; in the show it runs on";
    private const string SoundWords = "reacts to sound: in a file it is drawn as in silence";
    private const string TrailWords = "starts with an empty trail";

    /// <summary>The generators whose picture in a file is known to be the air's, but for the words a verdict adds. One the catalogue gains
    /// later is left out until it is written here.</summary>
    public static readonly FrozenSet<string> Generators = FrozenSet.Create(StringComparer.OrdinalIgnoreCase,
        "pattern.testcard", "pattern.grid", "pattern.checker", "pattern.bars", "pattern.ramp", "pattern.focus", "pattern.geometry", "pattern.flat",
        "pattern.ledwall", "pattern.videowall", "pattern.blend", "pattern.motion", "pattern.colorcycle", "pattern.syncmarks", "pattern.framecode",
        "pattern.identify", "pattern.convergence", "pattern.uvchecker", "fractal.mandelbrot", "fractal.julia", "fractal.burningship", "fractal.newton",
        "fractal.warp", "fractal.mandelbulb", "fractal.mandelbox", "fractal.kifs", "particles.field", "particles.flow", "particles.image",
        "reactive.scene", "effect.sweep", "effect.outline", "effect.relight");

    /// <param name="playing">The items each playlist of the run plays; a playlist that is not here is left out.</param>
    /// <param name="effect">An effect kind this node has.</param>
    /// <param name="quarantined">Whether this node keeps that kind off the air.</param>
    public static ExportOutput Judge(Project project, Output output, IReadOnlyDictionary<string, ImmutableArray<PlaylistItem>> playing,
        Func<string, FxKind?> effect, Func<string, bool> quarantined)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(output);
        var walk = new Walk(project, playing, effect, quarantined);
        walk.Output(output);
        var pictures = walk.Leaves.Where(l => l.Picture).ToList();
        var refused = pictures.Count == 0 ? "it shows nothing"
            : pictures.All(l => l.Verdict == ExportVerdict.Out) ? "all it shows is left out: " + string.Join("; ", pictures.Select(l => $"{l.Name} {l.Words}"))
            : "";
        return new ExportOutput(output, refused, [.. walk.Leaves], walk.Plays, walk.Moves) { Written = [.. walk.Written.Order(StringComparer.Ordinal)] };
    }

    /// <summary>What the show does that no file of it holds, one line each.</summary>
    public static ImmutableArray<string> NotInFiles(Project project, IEnumerable<Playlist> playing)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(playing);
        var lines = ImmutableArray.CreateBuilder<string>();
        var lists = playing.ToList();
        lines.AddRange(lists.Where(l => l.Chase is not null).Select(l => $"timecode: {l.Name} follows it on the air, and runs on its own in a file"));
        if (lists.SelectMany(l => l.Items).Any(i => ExportPlan.Heard(project, i) is not null))
            lines.Add(OwnLevels);
        if (project.Control.Bindings.Any(b => b.Enabled))
            lines.Add("a hand on a control: what it moves in the show stands still in a file");
        return lines.ToImmutable();
    }

    /// <summary>A generator's time class: live when it listens to this node's sound; history when a GPU field reads a picture (its
    /// births and drift follow the frames that picture had when they were drawn); else its kind's.</summary>
    public static TimeClass TimeOf(Generator g, GeneratorTraits traits, bool listens)
    {
        ArgumentNullException.ThrowIfNull(g);
        ArgumentNullException.ThrowIfNull(traits);
        if (listens)
            return TimeClass.Live;
        if (ParticleFlowSettings.IsKind(g.Kind) && g.Inputs.TryGetValue("source", out var source) && !source.IsNone
            && GeneratorCatalog.Find(g.Kind) is { } kind
            && ParticleFlowSettings.Resolve(g.Params, kindId: g.Kind).ReadsPicture(ParamValues.Number(g.Params, kind, "flow")))
            return TimeClass.History;
        return traits.Time;
    }

    /// <summary>True when a generator reads this node's own sound: its kind listens and its sound is up, or a binding reads a live source.</summary>
    public static bool Listens(Generator g, GeneratorTraits traits)
    {
        ArgumentNullException.ThrowIfNull(g);
        ArgumentNullException.ThrowIfNull(traits);
        if (traits.ReadsAudio && GeneratorCatalog.Find(g.Kind) is { } kind && kind.Param("sound") is not null
            && ParamValues.Number(g.Params, kind, "sound") > 0)
            return true;
        foreach (var b in g.Bindings)
            if (b.Enabled && ModSource.TryParse(b.Source, out var s, out _) && s.IsAudio)
                return true;
        return false;
    }

    private sealed class Walk(Project project, IReadOnlyDictionary<string, ImmutableArray<PlaylistItem>> playing, Func<string, FxKind?> effect,
        Func<string, bool> quarantined)
    {
        // What was met already, and how: pictures may show one another in a circle.
        private readonly HashSet<(SourceRef Source, bool Picture, bool OfItem, string? Canvas)> _met = [];

        // Whose name and colour a pattern that writes them has: the output's, or, on a canvas, the canvas's own, whoever shows it.
        private string _name = "", _color = "";
        private string? _canvas;

        /// <summary>Each once, in the order met: one that is seen and read is a picture.</summary>
        public List<ExportLeaf> Leaves { get; } = [];
        public HashSet<string> Written { get; } = new(StringComparer.Ordinal);
        public bool Plays { get; private set; }
        public bool Moves { get; private set; }

        public void Output(Output o)
        {
            (_name, _color) = (o.Name, project.FindProjector(o.ProjectorId)?.Color ?? "");
            Effects(o.Fx);
            switch (o.Mode)
            {
                case OutputMode.Projector when project.FindProjector(o.ProjectorId) is not null:
                    foreach (var sf in project.Stage.Surfaces)
                    {
                        // A pixel-mapped surface is drawn as its quad on its own projector; any other needs its mesh.
                        var placed = sf.Pixel is { } quad ? quad.ProjectorId == o.ProjectorId : project.FindMesh(sf.MeshId) is not null;
                        if (!sf.Visible || sf.Opacity <= 0 || !placed)
                            continue;
                        Effects(sf.Fx);
                        Bound(sf.Id, sf.Name, sf.Bindings);
                        Source(sf.Content.Source);
                    }
                    break;
                case OutputMode.Canvas:
                    Source(SourceRef.Canvas(o.Source.Id));
                    break;
                case OutputMode.Source:
                    Source(o.Source);
                    break;
            }
        }

        private void Add(string id, string name, bool picture, ExportVerdict verdict, string words)
        {
            var leaf = new ExportLeaf(id, name, picture, verdict, words);
            var at = Leaves.FindIndex(l => l with { Picture = picture } == leaf);
            if (at < 0)
                Leaves.Add(leaf);
            else if (picture)
                Leaves[at] = leaf;
        }

        /// <param name="picture">Seen on the output; not when a generator reads it.</param>
        /// <param name="ofItem">A playlist's own item, whose clock starts with the item on the air too.</param>
        private void Source(SourceRef source, bool picture = true, bool ofItem = false)
        {
            if (source.IsNone || !_met.Add((source, picture, ofItem, _canvas)))
                return;
            void Leaf(string name, ExportVerdict verdict, string words) => Add(source.Id, name, picture, verdict, words);
            void Gone() => Leaf(source.ToString(), ExportVerdict.Out, "is not in the show");
            switch (source.Kind)
            {
                case SourceKind.Color:
                    Leaf(source.Id, ExportVerdict.In, "");
                    break;
                case SourceKind.Media when project.FindMedia(source.Id) is { } media:
                    Media(media, ofItem, Leaf);
                    break;
                case SourceKind.Generator when project.FindGenerator(source.Id) is { } generator:
                    Generator(generator, ofItem, Leaf);
                    break;
                case SourceKind.Canvas when project.FindCanvas(source.Id) is { } canvas:
                    var over = (_name, _color, _canvas);
                    (_name, _color, _canvas) = (canvas.Name, "", canvas.Id);
                    foreach (var layer in canvas.Layers)
                    {
                        if (!layer.Visible || layer.Opacity <= 0 || layer.Rect.IsEmpty)
                            continue;
                        Effects(layer.Fx);
                        Bound(layer.Id, layer.Name, layer.Bindings);
                        Source(layer.Source, picture);
                    }
                    (_name, _color, _canvas) = over;
                    break;
                case SourceKind.Playlist when project.FindPlaylist(source.Id) is { } list:
                    if (playing.TryGetValue(list.Id, out var items))
                        Items(items, picture);
                    else
                        Leaf(list.Name, ExportVerdict.Out, playing.Count == 0 ? $"is a playlist: name it, PLAYLIST {WireGrammar.Quote(list.Id)}, and it is in the file"
                            : "is not in this run: nobody can know where it would be");
                    break;
                case SourceKind.Media or SourceKind.Generator or SourceKind.Canvas or SourceKind.Playlist:
                    Gone();
                    break;
                case SourceKind.Live:
                    Leaf(source.Id, ExportVerdict.Out, "is live");
                    break;
                case SourceKind.Timer:
                    Leaf("Stagewatch's timer", ExportVerdict.Out, "is live");
                    break;
                default:
                    Leaf(source.ToString(), ExportVerdict.Out, "is a kind of picture this node does not know");
                    break;
            }
        }

        private void Media(MediaItem media, bool ofItem, Action<string, ExportVerdict, string> leaf)
        {
            switch (media.Kind)
            {
                case MediaKind.Video or MediaKind.ImageSequence:
                    Moves = true;
                    leaf(media.Name, ofItem ? ExportVerdict.In : ExportVerdict.Word, ofItem ? "" : ClockWords);
                    break;
                case MediaKind.Image:
                    leaf(media.Name, ExportVerdict.In, "");
                    break;
                case MediaKind.Audio:
                    leaf(media.Name, ExportVerdict.Out, "has no picture");
                    break;
                case MediaKind.Web or MediaKind.Embed or MediaKind.Stream:
                    leaf(media.Name, ExportVerdict.Out, "is live");
                    break;
                default:
                    leaf(media.Name, ExportVerdict.Out, "is a kind of media this node does not know");
                    break;
            }
        }

        private void Items(ImmutableArray<PlaylistItem> items, bool picture)
        {
            Plays = true;
            Moves |= items.Length > 1;
            foreach (var item in items)
            {
                Effects(item.Fx, ofItem: true);
                if (item.Rate >= 2 && item.Source.Kind == SourceKind.Media && project.FindMedia(item.Source.Id) is { Kind: MediaKind.Video or MediaKind.ImageSequence })
                    Add(item.Id, item.Label, false, ExportVerdict.Word, "every frame is used; on the air some are dropped");
                Source(item.Source, picture, ofItem: true);
            }
        }

        private void Generator(Generator g, bool ofItem, Action<string, ExportVerdict, string> leaf)
        {
            var name = g.Name.Length > 0 ? g.Name : g.Kind;
            if (GeneratorCatalog.Find(g.Kind) is not { } kind)
            {
                leaf(name, ExportVerdict.Out, $"is a {g.Kind}, which this node does not have");
                return;
            }
            if (!Generators.Contains(kind.Id))
            {
                leaf(name, ExportVerdict.Out, $"is a {g.Kind}, which no file is known to hold as the air shows it");
                return;
            }
            Write(kind, g);
            var traits = GeneratorTraits.Of(g.Kind);
            var words = new List<string>();
            switch (TimeOf(g, traits, Listens(g, traits)))
            {
                case TimeClass.Pure or TimeClass.Bounded:
                    break;
                case TimeClass.Live:
                    words.Add(SoundWords);
                    break;
                case TimeClass.History:
                    words.Add(TrailWords);
                    break;
                default:
                    leaf(name, ExportVerdict.Out, "keeps a time this node does not know");
                    return;
            }
            // One that moves only when it is told to ("animate"), when it is.
            var animated = kind.Animated && (kind.Param("animate") is null || kind.Value(g.Params, "animate") == "true");
            Moves |= animated;
            Say(words, g.Bindings, animated && !ofItem);
            leaf(name, words.Count == 0 ? ExportVerdict.In : ExportVerdict.Word, string.Join("; ", words));
            foreach (var input in g.Inputs.Values)
                Source(input, picture: false);
        }

        /// <summary>The patterns that say who they are on.</summary>
        private void Write(GeneratorKind kind, Generator g)
        {
            var identify = kind.Id == "pattern.identify";
            if (!identify && (kind.Id != "pattern.testcard" || kind.Value(g.Params, "identity") != "true"))
                return;
            Written.Add("the name " + _name);
            if (identify && _color.Length > 0)
                Written.Add("the colour " + _color);
        }

        private void Effects(FxChain chain, bool ofItem = false)
        {
            if (chain.IsEmpty)
                return;
            foreach (var slot in chain.Slots)
            {
                if (slot.Bypass || slot.Mix <= 0)
                    continue;
                var kind = effect(slot.Kind);
                var name = slot.Name.Length > 0 ? slot.Name : kind?.Name ?? slot.Kind;
                var passedOver = kind is null ? "is an effect this node does not have: it is passed over, as on the air"
                    : quarantined(slot.Kind) ? "is in quarantine on this node: it is passed over, as on the air"
                    : kind.Traits.ReadsWallClock ? "reads the time of day: it is passed over"
                    : kind.Traits.NativeCode ? "runs a plug-in's own code: it is passed over"
                    : "";
                if (kind is null || passedOver.Length > 0)
                {
                    Add(slot.Id, name, false, ExportVerdict.Out, passedOver);
                    continue;
                }
                Moves |= kind.Moves;
                var words = new List<string>();
                if (kind.Traits.ReadsAudio)
                    words.Add(SoundWords);
                if (kind.Traits.HistoryDependent)
                    words.Add(TrailWords);
                Say(words, slot.Bindings, kind.Moves && !(ofItem && slot.OriginNs == 0));
                Add(slot.Id, name, false, words.Count == 0 ? ExportVerdict.In : ExportVerdict.Word, string.Join("; ", words));
            }
        }

        /// <summary>A layer's or a surface's own bindings, said when they are not the show's to the frame.</summary>
        private void Bound(string id, string name, ImmutableArray<ParamBinding> bindings)
        {
            var words = new List<string>();
            Say(words, bindings, false);
            if (words.Count > 0)
                Add(id, name, false, ExportVerdict.Word, string.Join("; ", words));
        }

        /// <summary>What bindings make of what they drive, each once, and the clock's words last when its owner or one of them keeps time.</summary>
        private void Say(List<string> words, ImmutableArray<ParamBinding> bindings, bool clock)
        {
            void Once(string said)
            {
                if (!words.Contains(said, StringComparer.Ordinal))
                    words.Add(said);
            }
            foreach (var b in bindings.IsDefault ? [] : bindings)
            {
                if (!b.Enabled)
                    continue;
                Moves = true;
                if (!ModSource.TryParse(b.Source, out var s, out _))
                    Once($"one of its bindings reads '{b.Source}', which this node does not know");
                else if (s.IsAudio)
                    Once(SoundWords);
                else if (s.Kind != ModSourceKind.Lfo || s.PeriodInBeats)
                    Once(project.Tempo.Source == "detect" ? "the tempo is followed by ear on the air: a file keeps the show's own" : "its beat starts with the run");
                else
                    clock = true;
            }
            if (clock)
                Once(ClockWords);
        }
    }
}
