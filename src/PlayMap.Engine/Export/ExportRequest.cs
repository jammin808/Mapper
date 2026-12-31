using System.Collections.Immutable;
using PlayMap.Core.Content;
using PlayMap.Core.Effects;
using PlayMap.Core.Export;
using PlayMap.Core.Media;
using PlayMap.Core.Model;
using PlayMap.Core.Time;
using PlayMap.Engine.Content;
using PlayMap.Engine.Rendering;
using PlayMap.Render.Effects;

namespace PlayMap.Engine.Export;

/// <summary>A playlist of the run and the place in it of the item its GO is for.</summary>
public readonly record struct ExportStart(string ListId, int First);

/// <summary>All an export is drawn from: nothing of the node is read once this is made.</summary>
/// <param name="Project">The frozen show (<see cref="Freeze"/>) as its own JSON.</param>
/// <param name="ProjectFolder">Where its meshes and measured maps are.</param>
/// <param name="NodeId">The node's own, which the frame codes in a picture say.</param>
/// <param name="Files">Each library item as the node plays it: the version it picked, <see cref="MediaItem.Location"/> its file here.</param>
/// <param name="Starts">The playlists the run's one GO starts; every other stays idle, and black.</param>
/// <param name="Outputs">The outputs asked for, by id.</param>
public sealed record ExportRequest(string Project, string? ProjectFolder, string NodeId, ImmutableArray<MediaItem> Files,
    ImmutableArray<ExportStart> Starts, ImmutableArray<string> Outputs, FrameRate Rate)
{
    /// <summary>The run's sound, which goes into the first output's file; empty for a run without any.</summary>
    public ImmutableArray<RunSound> Sound { get; init; } = [];

    /// <summary>The show as a file draws it: nothing is sent and no picture is held back for a slower display; what is timed from the
    /// moment it was made begins at the first frame, a bounded field with its run-in behind it; an effect a file leaves out is
    /// bypassed; a playlist that follows timecode runs on its own.</summary>
    /// <param name="outputs">Those asked for. Each is whole, and so is every output it blends with. The others keep their number, and a
    /// projector its size, for a surface's picture is as large as the largest needs; they show nothing, so nothing wrong with them, or with
    /// a mesh no surface is on, stops a file.</param>
    /// <param name="quarantined">The effects this node will not draw, by content hash.</param>
    public static Project Freeze(Project project, IReadOnlyCollection<string> outputs, IReadOnlySet<string> quarantined)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(outputs);
        ArgumentNullException.ThrowIfNull(quarantined);
        var catalog = FxCatalog.For(project.FxAssets);
        bool Draws(FxSlot slot) => catalog.Find(slot.Kind) is { Traits: { ReadsWallClock: false, NativeCode: false } } kind
            && !(catalog.Source(kind.Id) is { } files && quarantined.Contains(files.Hash));
        FxChain Fx(FxChain chain) => chain.IsEmpty ? chain
            : new([.. chain.Slots.Select(s => s with { OriginNs = 0, Bypass = s.Bypass || !Draws(s) })]);
        var blends = project.Outputs.Any(o => outputs.Contains(o.Id) && BlendInputs.Blends(o));
        Output Shown(Output o) => outputs.Contains(o.Id) || (blends && BlendInputs.Blends(o)) ? o with { Fx = Fx(o.Fx), LatencyMs = 0 }
            : o with
            {
                Enabled = o.Enabled && o.Mode == OutputMode.Projector && o.ProjectorId is not null,
                ProjectorId = "",
                Warp = OutputWarp.None,
                Blend = o.Blend with { Auto3D = false },
                Masks = [],
                Measured = null,
                Fx = FxChain.Empty,
            };
        var shown = project.Outputs.Select(Shown).ToList();
        var stage = shown.Any(o => o.Mode == OutputMode.Projector && project.FindProjector(o.ProjectorId) is not null);
        return project with
        {
            Sends = [],
            Leds = LedRig.Empty,
            Generators = [.. project.Generators.Select(g => g with
            {
                OriginNs = GeneratorTraits.Of(g.Kind).Time == TimeClass.Bounded ? -(long)(ContentBoard.HorizonSeconds(g) * 1e9) : 0,
                Morph = null,
            })],
            Timecode = TimecodeModel.Empty,
            Playlists = [.. project.Playlists.Select(l => l with { Chase = null, Items = [.. l.Items.Select(i => i with { Fx = Fx(i.Fx) })] })],
            Canvases = [.. project.Canvases.Select(c => c with { Fx = Fx(c.Fx), Layers = [.. c.Layers.Select(y => y with { Fx = Fx(y.Fx) })] })],
            Stage = project.Stage with
            {
                Meshes = [.. project.Stage.Meshes.Where(m => stage && project.Stage.Surfaces.Any(s => s.Visible && s.MeshId == m.Id))],
                Surfaces = [.. project.Stage.Surfaces.Select(s => s with { Fx = Fx(s.Fx) })],
            },
            Outputs = [.. shown],
        };
    }
}
