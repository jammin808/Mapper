using System.Collections.Immutable;
using PlayMap.Core.Content;
using PlayMap.Core.Effects;
using PlayMap.Core.Led;
using PlayMap.Core.Model;
using PlayMap.Core.Playback;
using PlayMap.Engine.Playback;
using PlayMap.Engine.VideoIo;
using PlayMap.Render.Effects;
using PlayMap.Render.Passes;

namespace PlayMap.Engine;

/// <summary>What an output's picture comes from at a leader instant, as the render reads the project: a source output its source,
/// a canvas output its canvas's layers, a projector output the stage's surfaces — only what is drawn (a visible layer or surface
/// with some opacity; a surface on a mesh the project holds, or pixel-mapped on this output's projector; a canvas with a size,
/// and a canvas or a playlist no deeper than the render nests them and never inside itself). A canvas is composed once a frame,
/// where the output first reaches it: reached again it is that same picture, whatever was too deep to draw in it the first
/// time; one reached too deep is black there and composed where it is next reached. A playlist on the way is one the output
/// shows, idle or not; past it only what its item on the air draws through it is followed (a canvas, another playlist; both
/// items while one mixes into the next). The air's blackout, a test pattern and a panic's safe look stand over all of it and are said
/// by their own items.</summary>
internal sealed class OutputPicture
{
    private readonly Project _project;
    private readonly PlaybackSnapshot _playback;
    private readonly long _leaderNs;

    // The playlists being played on the way down, and the canvases composed so far (the one being composed among them).
    private readonly HashSet<string> _playing = new(StringComparer.Ordinal);
    private readonly HashSet<string> _composed = new(StringComparer.Ordinal);

    // How many generators read one another on the way here.
    private int _reading;

    private OutputPicture(Project project, PlaybackSnapshot playback, long leaderNs)
    {
        _project = project;
        _playback = playback;
        _leaderNs = leaderNs;
    }

    /// <summary>The playlists the output shows, idle or not.</summary>
    public HashSet<string> Playlists { get; } = new(StringComparer.Ordinal);

    /// <summary>Whether a Stagewatch timer is among what is drawn. A timer that is a playlist's own item is not: a playlist draws only its
    /// items' media, live inputs and drawn pictures.</summary>
    public bool Timer { get; private set; }

    /// <summary>Whether anything drawn is another picture from one frame to the next: a live input, a timer, a clip, a stream, a page, a
    /// generator that moves, a playlist that plays, or an effect or a binding that does over something still. A still, a colour and a
    /// static pattern are not.</summary>
    public bool Moves { get; private set; }

    public static OutputPicture Of(Project p, Output o, PlaybackSnapshot playback, long leaderNs)
    {
        var picture = new OutputPicture(p, playback, leaderNs);
        picture.Over(o.Fx);
        switch (o.Mode)
        {
            case OutputMode.Projector when p.FindProjector(o.ProjectorId) is not null:
                foreach (var sf in p.Stage.Surfaces)
                {
                    // A pixel-mapped surface is drawn as its quad on its own projector; any other needs its mesh.
                    var placed = sf.Pixel is { } quad ? string.Equals(quad.ProjectorId, o.ProjectorId, StringComparison.Ordinal) : p.FindMesh(sf.MeshId) is not null;
                    if (!sf.Visible || sf.Opacity <= 0 || !placed)
                        continue;
                    picture.Over(sf.Fx, sf.Bindings);
                    picture.Walk(sf.Content.Source, 0);
                }
                break;
            case OutputMode.Canvas:
                picture.Walk(SourceRef.Canvas(o.Source.Id), 0);
                break;
            case OutputMode.Source:
                picture.Walk(o.Source, 0);
                break;
        }
        return picture;
    }

    /// <summary>Whether anything this node puts out moves now: on an output that is on, in a panic's safe look, on a send that is on,
    /// on the LEDs this machine sends, or a playlist that plays (on an output or not).</summary>
    public static bool AnyMoves(EngineCore engine)
    {
        ArgumentNullException.ThrowIfNull(engine);
        if (engine.IsAnimating)
            return true;
        var p = engine.Store.Project;
        var playback = engine.Playback.Snapshot;
        var now = engine.LeaderNowNs;
        if (p.Outputs.Any(o => o.Enabled && Of(p, o, playback, now).Moves))
            return true;
        bool Shown(SourceRef source)
        {
            var picture = new OutputPicture(p, playback, now);
            picture.Walk(source, 0);
            return picture.Moves;
        }
        return engine.Air.Panic is { } panic && panic.Outputs.Any(x => x.Safe is { } look && Shown(look))
            || p.Sends.Any(s => s.Enabled && SendShape.TryTap(s.Tap, out var kind, out var target, out var tapped, out _)
                && (kind == SendTapKind.Canvas ? Shown(SourceRef.Canvas(target)) : kind == SendTapKind.Source && tapped is not null && Shown(tapped)))
            || engine.Led.Master && engine.Led.PlanFor(p).Groups.Any(g => g.Binding is LedBinding.Canvas or LedBinding.Source && Shown(g.Source));
    }

    private void Walk(SourceRef source, int canvases)
    {
        switch (source.Kind)
        {
            case SourceKind.Timer:
                Timer = true;
                Moves = true;
                break;
            case SourceKind.Live:
                Moves = true;
                break;
            case SourceKind.Media:
                Moves |= _project.FindMedia(source.Id) is { Kind: not (MediaKind.Image or MediaKind.Audio) };
                break;
            case SourceKind.Generator:
                if (_project.FindGenerator(source.Id) is { } generator)
                    Moves |= Drives(generator.Bindings) || generator.Morph is not null || Animated(generator) || InputMoves(generator);
                break;
            case SourceKind.Canvas:
                if (_project.FindCanvas(source.Id) is not { Width: >= 1, Height: >= 1 } canvas || canvases >= ContextBuilder.CanvasDepth || !_composed.Add(canvas.Id))
                    break;
                foreach (var layer in canvas.Layers)
                {
                    if (!layer.Visible || layer.Opacity <= 0 || layer.Rect.IsEmpty)
                        continue;
                    Over(layer.Fx, layer.Bindings);
                    Walk(layer.Source, canvases + 1);
                }
                break;
            case SourceKind.Playlist:
                if (_project.FindPlaylist(source.Id) is null || _playing.Count >= ContextBuilder.PlaylistDepth || !_playing.Add(source.Id))
                    break;
                Playlists.Add(source.Id);
                if (_playback.Playlists.GetValueOrDefault(source.Id) is { IsIdle: false } lane)
                {
                    Moves |= lane.Clip.State == TransportState.Playing;
                    Through(lane.At(_leaderNs).Source, canvases);
                    if (lane.MixAt(_leaderNs) is not null)
                        Through(lane.NextSource, canvases);
                }
                _playing.Remove(source.Id);
                break;
        }
    }

    // The pictures a generator reads are its own business: what they draw is no picture of the output's, and only whether they move counts.
    private bool InputMoves(Generator generator)
    {
        if (_reading >= ContextBuilder.CanvasDepth)
            return false;
        foreach (var input in generator.Inputs.Values)
        {
            var read = new OutputPicture(_project, _playback, _leaderNs) { _reading = _reading + 1 };
            read.Walk(input, 0);
            if (read.Moves)
                return true;
        }
        return false;
    }

    // An item's picture is followed only where the render routes the playlist to it: a canvas, another playlist or a generator, which is
    // drawn from the show's time and not from its item's, and is a still picture or a moving one whatever its playlist's transport does. So
    // is a live input.
    private void Through(SourceRef item, int canvases)
    {
        if (item.Kind is SourceKind.Canvas or SourceKind.Playlist or SourceKind.Generator)
            Walk(item, canvases);
        else
            Moves |= item.Kind == SourceKind.Live;
    }

    private void Over(FxChain chain, ImmutableArray<ParamBinding> bindings = default)
    {
        if (!chain.IsEmpty)
        {
            var kinds = FxCatalog.For(_project.FxAssets);
            Moves |= chain.Slots.Any(s => !s.Bypass && s.Mix > 0 && (Drives(s.Bindings) || kinds.Find(s.Kind) is { Moves: true }));
        }
        Moves |= Drives(bindings);
    }

    private static bool Drives(ImmutableArray<ParamBinding> bindings) => !bindings.IsDefaultOrEmpty && bindings.Any(b => b.Enabled);

    /// <summary>A kind that moves; one that moves only when it is told to ("animate"), when it is.</summary>
    private static bool Animated(Generator generator) =>
        GeneratorCatalog.Find(generator.Kind) is { Animated: true } kind
        && (kind.Param("animate") is not { } told || string.Equals(generator.Params.Get("animate") ?? told.Default, "true", StringComparison.OrdinalIgnoreCase));
}
