using System.Collections.Immutable;
using System.Globalization;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Site;

namespace PlayMap.Core.Drawing;

/// <summary>How a row of a drawing, or a layer, stands to what is on the stage.</summary>
public enum DrawnState
{
    /// <summary>Not here: it can be taken in.</summary>
    New,

    /// <summary>Here, as this drawing has it.</summary>
    Here,

    /// <summary>Here, and drawn with another shape, or turned.</summary>
    Changed,

    /// <summary>Here, the same shape drawn elsewhere, and nobody has moved it since a drawing put it there.</summary>
    Moved,

    /// <summary>Here, and moved by a hand.</summary>
    ByHand,

    /// <summary>On more than one surface here.</summary>
    Copied,

    /// <summary>Here as part of a layer that was taken whole.</summary>
    InLayer,

    /// <summary>Not offered, with its reason.</summary>
    NotOffered,

    /// <summary>A projector: its place is said, and nothing is made of it.</summary>
    Place,

    /// <summary>On the stage from an earlier drawing, and not in this one.</summary>
    Gone,
}

/// <summary>A row as it stands to the stage. <paramref name="To"/> is where a piece moved in the drawing now belongs, null when there is
/// nothing safe to offer; nothing here is ever moved by itself.</summary>
public sealed record PlannedRow(DrawingRow Row, DrawnState State, string SurfaceId, string Words, Vec3d? To = null)
{
    /// <summary>What a person may send for it ("" when there is nothing).</summary>
    public string Line => Move(SurfaceId, To);

    internal static string Move(string surface, Vec3d? to) => to is { } at ? $"SET {surface} transform.position {ProjectJson.SerializeEntity(at)}" : "";
}

/// <summary>A layer as it stands to the stage. <paramref name="Rows"/> are what one surface of it holds. For one that is here they are the
/// pieces it was made of, wherever this drawing has them now. For any other they are its objects, but for the ones here by themselves
/// (<paramref name="BySelf"/>), the ones that came with another layer (<paramref name="Elsewhere"/>) and the ones not offered; its screens are
/// never among them.</summary>
public sealed record PlannedLayer(DrawnLayer Layer, DrawnState State, string SurfaceId, ImmutableArray<DrawingRow> Rows, DrawnFacts? Facts, int BySelf, int Elsewhere,
    int NotOffered, string Words, Vec3d? To = null)
{
    /// <summary>Taken as one before: what is drawn in it since is no part of that surface.</summary>
    public bool IsHere => State is not (DrawnState.New or DrawnState.NotOffered);

    public string Line => PlannedRow.Move(SurfaceId, To);
}

/// <summary>A surface an earlier drawing put here that this one has no row for: it does not have it, or has it with nothing to take in.</summary>
public sealed record GonePiece(string SurfaceId, string Name, string Words)
{
    /// <summary><see cref="DrawnState.Gone"/>, or <see cref="DrawnState.Changed"/> for one that is still in the drawing.</summary>
    public DrawnState State { get; init; } = DrawnState.Gone;
}

/// <summary>A proposal told against a stage. A piece is known by its UUID and never by its name. Its shape is compared before its place: the
/// pivot is the middle of the box, so a wall drawn longer at one end has another pivot without having moved. Where a drawing's zero stands
/// on the stage now comes from what each surface remembers (<see cref="DrawnFrom"/>), or from the stage's own record of the drawing when
/// none is left (<see cref="DrawingZero"/>), so it follows SITE ORIGIN. Nothing here changes a surface: a difference is said, and at most a
/// line is offered. Immutable; made anew for another project.</summary>
public sealed class DrawingPlan
{
    /// <summary>Lengths and places this near are the same.</summary>
    private const double LengthM = 0.001;

    private const double AreaPart = 0.001;

    /// <summary>A surface turned by less than this has not been turned (0.05°).</summary>
    private const double TurnRad = 0.05 * Math.PI / 180;

    /// <summary>What a surface was made of, by the UUID of its piece or its layer.</summary>
    private readonly Dictionary<string, List<Surface>> _here = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The layers taken whole, by the UUID of each piece that went into them.</summary>
    private readonly Dictionary<string, List<Surface>> _within = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What this drawing has that a surface can come from, by UUID: its layers (null), screens and objects. What is no UUID is in
    /// none: two drawings that share nothing else may both have it.</summary>
    private readonly Dictionary<string, DrawingRow?> _drawn = new(StringComparer.OrdinalIgnoreCase);
    private readonly Project _project;

    /// <summary>The stage's record of this drawing; null when it has none.</summary>
    private readonly DrawingZero? _kept;
    private readonly int[] _counts = new int[Enum.GetValues<DrawnState>().Length];

    private DrawingPlan(DrawingProposal proposal, Project project)
    {
        Proposal = proposal;
        _project = project;
        foreach (var s in project.Stage.Surfaces)
        {
            if (s.Drawing is not { } d)
                continue;
            Add(_here, d.Uuid, s);
            // Once each, whatever a line wrote in the record.
            foreach (var piece in d.Pieces.Distinct(StringComparer.OrdinalIgnoreCase))
                Add(_within, piece, s);
        }
        foreach (var layer in proposal.Layers.Where(l => MvrScene.Names(l.Uuid)))
            _drawn[layer.Uuid] = null;
        foreach (var row in proposal.Rows.Where(r => r.Kind != DrawnKind.Projector && MvrScene.Names(r.Uuid)))
            _drawn[row.Uuid] = row;
        _kept = KeptOf();
        (Frame, FrameFault) = FrameOf();
        var objects = proposal.Rows.Where(r => r.Kind == DrawnKind.Piece).ToLookup(r => r.Layer);
        Layers = [.. proposal.Layers.Select(l => Told(l, objects[l.Number]))];
        Rows = [.. proposal.Rows.Select(Told)];
        Gone = [.. GoneOf()];
        Before = BeforeOf();
        ZeroNote = project.Stage.Site.IsSet && _kept is null && !project.Stage.Surfaces.Any(IsOfThis) && MayHaveBeenHere()
            ? "nothing of this drawing is here, and the project does not say whether it was taken in before, so its zero is put at the stage's zero as it is now, which SITE ORIGIN may have moved since" : "";
        foreach (var row in Rows)
            _counts[(int)row.State]++;
        foreach (var piece in Gone)
            _counts[(int)piece.State]++;
        Words = WordsOf();
    }

    /// <summary>Tells <paramref name="proposal"/> against the project's stage.</summary>
    public static DrawingPlan Against(DrawingProposal proposal, Project project)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        ArgumentNullException.ThrowIfNull(project);
        return new DrawingPlan(proposal, project);
    }

    public DrawingProposal Proposal { get; }

    /// <summary>True while nothing this was told against has changed.</summary>
    public bool TellsOf(Project project)
    {
        ArgumentNullException.ThrowIfNull(project);
        return project.Stage.Surfaces == _project.Stage.Surfaces && project.Stage.Drawings == _project.Stage.Drawings && project.Stage.Meshes == _project.Stage.Meshes
            && project.Show.Locks == _project.Show.Locks && project.Stage.Site.IsSet == _project.Stage.Site.IsSet;
    }

    /// <summary>The proposal's rows, in its order.</summary>
    public ImmutableArray<PlannedRow> Rows { get; }

    public ImmutableArray<PlannedLayer> Layers { get; }

    public ImmutableArray<GonePiece> Gone { get; }

    /// <summary>The move from the drawing's axes to the stage's: as what is here of the drawing says, or as the stage kept it when nothing is, and none
    /// for a drawing nothing was taken in from.</summary>
    public StageMove Frame { get; }

    /// <summary>What is here disagrees about where the drawing's zero stands, both places named ("" when it agrees). Nothing new can be put
    /// right then.</summary>
    public string FrameFault { get; }

    /// <summary>Said before anything else when the stage holds pieces of drawings and this drawing has none of them, or has a layer of them and
    /// other objects in it than went into what is here ("" otherwise): to take all of it in lays a second stage over the first.</summary>
    public string Before { get; }

    /// <summary>Said where the stage has a site and nothing on it can say whether this drawing was taken in before, and where its zero stood then
    /// ("" otherwise): a project of a build that kept no record of it, or one that keeps as many as it can.</summary>
    public string ZeroNote { get; }

    /// <summary>Where this drawing's piece stands on the stage as it is now, by its middle in the drawing.</summary>
    public Transform3 PlaceOf(Vec3d pivot) => Put(Frame, pivot);

    /// <summary>Where a drawing puts what it draws at <paramref name="pivot"/>: turned only as far as the stage has been since.</summary>
    private static Transform3 Put(StageMove frame, Vec3d pivot) => frame.Apply(Transform3.Identity with { Position = pivot });

    /// <summary>The move a surface remembers: from where its drawing drew it to where that put it, moved with the stage since.</summary>
    private static StageMove MoveOf(DrawnFrom d)
    {
        var turn = Mat3d.FromRotationVector(d.Placed.Rotation);
        return new StageMove(turn, d.Placed.Position - turn * d.Drawn);
    }

    private static void Add(Dictionary<string, List<Surface>> to, string uuid, Surface s)
    {
        if (!to.TryGetValue(uuid, out var on))
            to[uuid] = on = [];
        on.Add(s);
    }

    /// <summary>True for what this drawing has, with something of it to take in or not.</summary>
    private bool Has(string uuid) => _drawn.ContainsKey(uuid) || Proposal.Bare.ContainsKey(uuid);

    /// <summary>True for a surface that came from something this drawing has.</summary>
    private bool IsOfThis(Surface s) => s.Drawing is { } d && (Has(d.Uuid) || d.Pieces.Any(Has));

    /// <summary>The stage's record of this drawing: the one that shares most with it, of equal ones the last taken from.</summary>
    private DrawingZero? KeptOf()
    {
        DrawingZero? kept = null;
        var most = 1;
        foreach (var d in _project.Stage.Drawings ?? [])
        {
            var shared = d.Uuids.Count(Has);
            if (shared >= most)
                (kept, most) = (d, shared);
        }
        return kept;
    }

    /// <summary>True where something was taken in that no record speaks for, so this drawing may have been: a surface of a drawing the stage kept
    /// none of, or a mesh named as a taking in names one, by this file's mark or with no record at all; where records have been let go; and where
    /// one is kept of a drawing of this name, which nothing in this one is known by.</summary>
    private bool MayHaveBeenHere()
    {
        var kept = _project.Stage.Drawings ?? [];
        bool Spoken(DrawnFrom d) => kept.Any(k => string.Equals(k.File, d.File, StringComparison.OrdinalIgnoreCase) || k.Uuids.Contains(d.Uuid, StringComparer.OrdinalIgnoreCase));
        return kept.Length >= DrawingZero.Most || kept.Any(k => string.Equals(k.File, Proposal.File, StringComparison.OrdinalIgnoreCase)) || _project.Stage.Surfaces.Any(s => s.Drawing is { } d && !Spoken(d))
            || _project.Stage.Meshes.Any(m => MarkOf(m) is { } mark && (kept.IsEmpty || string.Equals(mark, Proposal.Mark, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>The folder and name of the mesh file made of this drawing's piece, without its end.</summary>
    public string MeshPath(string piece) => $"{MeshFolder}{Proposal.Mark}-{piece}";

    private const string MeshFolder = "meshes/";

    /// <summary>The mark of the drawing a mesh was made from, by its file's name (<see cref="MeshPath"/>); null for any other mesh.</summary>
    private string? MarkOf(MeshAsset mesh)
    {
        var end = MeshFolder.Length + Proposal.Mark.Length;
        return mesh.Path.Length > end && mesh.Path[end] == '-' && mesh.Path.StartsWith(MeshFolder, StringComparison.Ordinal) && mesh.Path[MeshFolder.Length..end] is var mark
            && mark.All(char.IsAsciiHexDigit) ? mark : null;
    }

    /// <summary>The stage's records once <paramref name="taken"/> of this drawing are on it: this drawing's says where its zero is, and is the
    /// newest.</summary>
    public ImmutableArray<DrawingZero> Keep(ImmutableArray<DrawingZero>? held, IEnumerable<TakenPiece> taken)
    {
        ArgumentNullException.ThrowIfNull(taken);
        var pieces = taken.ToArray();
        var from = pieces.SelectMany(t => t.Rows).Select(r => r.Layer).ToHashSet();
        // The layers they were taken from come first, so they are among the most that are kept. A drawing none of whose layers can be known
        // again is known by what else it holds: the pieces that were taken may be in no later one.
        var uuids = Proposal.Layers.OrderByDescending(l => from.Contains(l.Number)).Select(l => l.Uuid).Concat(pieces.Select(t => t.Uuid)).Concat(_kept?.Uuids ?? [])
            .Concat(Proposal.Layers.Any(l => MvrScene.Names(l.Uuid)) ? [] : Proposal.Rows.Select(r => r.Uuid))
            .Where(MvrScene.Names).Distinct(StringComparer.OrdinalIgnoreCase).Take(DrawingZero.MostUuids);
        return [.. (held ?? []).Where(d => _kept is null || !d.Uuids.SequenceEqual(_kept.Uuids)).TakeLast(DrawingZero.Most - 1), new DrawingZero(Proposal.File, PlaceOf(Vec3d.Zero)) { Uuids = [.. uuids] }];
    }

    private (StageMove Frame, string Fault) FrameOf()
    {
        Surface? first = null;
        var frame = _kept is { Zero: var zero } ? new StageMove(Mat3d.FromRotationVector(zero.Rotation), zero.Position) : StageMove.None;
        foreach (var s in _project.Stage.Surfaces)
        {
            if (s.Drawing is not { } d || !IsOfThis(s))
                continue;
            var move = MoveOf(d);
            if (first?.Drawing is not { } from)
            {
                (first, frame) = (s, move);
                continue;
            }
            if (Near(move.Apply(d.Drawn), frame.Apply(d.Drawn)) && Near(move.Apply(from.Drawn), frame.Apply(from.Drawn)) && Turned(move.R, frame.R) <= TurnRad)
                continue;
            return (frame, $"what is here disagrees about where the drawing stands: '{first.Name}' ({first.Id}) says that its zero is at {Say.Place(frame.T)} m"
                + $" and '{s.Name}' ({s.Id}) at {Say.Place(move.T)} m — nothing new of it can be put right");
        }
        return (frame, "");
    }

    private static bool Near(Vec3d a, Vec3d b) => Vec3d.Distance(a, b) <= LengthM;

    private static double Turned(Mat3d a, Mat3d b) => (a.Transposed() * b).ToRotationVector().Length;

    private static bool SamePlace(Transform3 a, Transform3 b) => Near(a.Position, b.Position) && Vec3d.Distance(a.Scale, b.Scale) <= LengthM
        && Turned(Mat3d.FromRotationVector(a.Rotation), Mat3d.FromRotationVector(b.Rotation)) <= TurnRad;

    private static bool SameShape(DrawnFrom was, DrawnFacts now) => was.Triangles == now.Triangles && SameSize(was.Size, now.Size)
        && Math.Abs(was.AreaM2 - now.AreaM2) <= AreaPart * Math.Max(was.AreaM2, now.AreaM2) && Near(was.Middle, now.Middle);

    private static bool SameSize(Vec3d a, Vec3d b) => Math.Abs(a.X - b.X) <= LengthM && Math.Abs(a.Y - b.Y) <= LengthM && Math.Abs(a.Z - b.Z) <= LengthM;

    private PlannedRow Told(DrawingRow row)
    {
        if (row.Kind == DrawnKind.Projector)
            return Projector(row);
        _here.TryGetValue(row.Uuid, out var on);
        _within.TryGetValue(row.Uuid, out var whole);
        if (row.Facts is not { } facts)
        {
            return new PlannedRow(row, DrawnState.NotOffered, (on ?? whole) is [var one] ? one.Id : "",
                "not offered: " + row.Fault + (on is not null ? $"; it is here as {Named(on)}" : whole is not null ? $"; it is here in {Named(whole)}" : ""));
        }
        if (on is not null)
        {
            var (state, surface, words, to) = Matched(on, facts);
            return new PlannedRow(row, state, surface, words, to);
        }
        if (whole is null)
            return new PlannedRow(row, DrawnState.New, "", "new");
        var own = row.Layer >= 1 && row.Layer <= Layers.Length && whole.Exists(s => string.Equals(s.Drawing!.Uuid, Layers[row.Layer - 1].Layer.Uuid, StringComparison.OrdinalIgnoreCase));
        return new PlannedRow(row, DrawnState.InLayer, whole.Count == 1 ? whole[0].Id : "", $"here with the whole of {(own ? "its layer" : "the layer it was in")}, on {Named(whole)}");
    }

    private PlannedRow Projector(DrawingRow row)
    {
        if (row.Fault.Length > 0)
            return new PlannedRow(row, DrawnState.NotOffered, "", "its place is not known: " + row.Fault);
        if (FrameFault.Length > 0)
            return new PlannedRow(row, DrawnState.NotOffered, "", FrameFault);
        var at = Say.Place(Frame.Apply(row.Place));
        // The line is a person's to finish: a drawing does not say which of the project's projectors it means.
        return new PlannedRow(row, DrawnState.Place, "", $"at {at} m — PROJECTOR PRIOR <projector> AT {at} takes its place; a drawing says neither which way it points nor its lens");
    }

    private PlannedLayer Told(DrawnLayer layer, IEnumerable<DrawingRow> objects)
    {
        var free = ImmutableArray.CreateBuilder<DrawingRow>();
        var (alone, elsewhere, bad) = (0, 0, 0);
        foreach (var row in objects)
        {
            if (_here.ContainsKey(row.Uuid))
                alone++;
            else if (_within.ContainsKey(row.Uuid))
                elsewhere++;
            else if (row.Facts is null)
                bad++;
            else
                free.Add(row);
        }
        var rows = free.ToImmutable();
        PlannedLayer As(DrawnState state, string surface, string words, Vec3d? to = null, DrawnFacts? facts = null) => new(layer, state, surface, rows, facts, alone, elsewhere, bad, words, to);
        if (layer.Fault.Length > 0)
            return As(DrawnState.NotOffered, "", "cannot be taken as one: " + layer.Fault);
        if (_here.TryGetValue(layer.Uuid, out var on))
        {
            // Against what went into the surface, and not against what the layer holds now: an object drawn in since is told by its own row.
            var since = rows.Length == 0 ? "" : $"; {Say.Count(rows.Length, "object drawn in it is", "objects drawn in it are")} not in that surface";
            rows = [.. on[0].Drawing!.Pieces.Distinct(StringComparer.OrdinalIgnoreCase).Select(p => _drawn.GetValueOrDefault(p)).OfType<DrawingRow>().Where(r => r.Facts is not null)];
            if (rows.IsEmpty)
                return As(DrawnState.Changed, on[0].Id, $"here as {Named(on)}, and this drawing has nothing for it" + since);
            var now = Together(rows.Select(r => r.Facts!));
            var (state, surface, words, to) = Matched(on, now);
            return As(state, surface, words + since, to, now);
        }
        if (rows.IsEmpty)
        {
            var here = alone == 0 ? "here with another layer" : elsewhere == 0 ? "here by itself" : "here already";
            return As(DrawnState.NotOffered, "", alone + elsewhere > 0 ? (bad > 0 ? "what can be read of it is " : "every object of it with a shape is ") + here
                : bad > 0 ? "no object of it can be read" : "no object in it but screens and what is not taken in");
        }
        var triangles = rows.Sum(r => (long)r.Facts!.Triangles);
        if (triangles > DrawingLimits.Default.SurfaceTriangles)
            return As(DrawnState.NotOffered, "", "it has too many triangles for one surface — take its objects by ROWS");
        var facts = Together(rows.Select(r => r.Facts!));
        // Each object is within reach, and all of them as one may not be.
        return Math.Max(facts.Size.X, Math.Max(facts.Size.Y, facts.Size.Z)) > DrawingLimits.Default.ReachM
            ? As(DrawnState.NotOffered, "", string.Create(CultureInfo.InvariantCulture, $"it is more than {DrawingLimits.Default.ReachM:N0} m across — take its objects by ROWS"))
            : As(DrawnState.New, "", "new", null, facts);
    }

    /// <summary>What pieces measure as one: the box of their boxes, and the middle of their area.</summary>
    internal static DrawnFacts Together(IEnumerable<DrawnFacts> pieces)
    {
        var (min, max) = (new Vec3d(double.MaxValue, double.MaxValue, double.MaxValue), new Vec3d(double.MinValue, double.MinValue, double.MinValue));
        var (middle, area, triangles) = (Vec3d.Zero, 0.0, 0);
        foreach (var f in pieces)
        {
            var (low, high) = (f.Pivot - f.Size / 2, f.Pivot + f.Size / 2);
            min = new Vec3d(Math.Min(min.X, low.X), Math.Min(min.Y, low.Y), Math.Min(min.Z, low.Z));
            max = new Vec3d(Math.Max(max.X, high.X), Math.Max(max.Y, high.Y), Math.Max(max.Z, high.Z));
            middle += (f.Pivot + f.Middle) * f.AreaM2;
            area += f.AreaM2;
            triangles = checked(triangles + f.Triangles);
        }
        var pivot = (min + max) / 2;
        return new DrawnFacts(triangles, max - min, area, middle / area - pivot, pivot);
    }

    /// <summary>Something here, against the shape and place this drawing has for it.</summary>
    private (DrawnState State, string Surface, string Words, Vec3d? To) Matched(List<Surface> on, DrawnFacts now)
    {
        if (on.Count > 1)
            return (DrawnState.Copied, "", $"here more than once, as {Named(on)}: which of them is the drawing's cannot be told", null);
        var s = on[0];
        var was = s.Drawing!;
        // The shape first: with another shape the pivot says nothing of a move.
        if (!SameShape(was, now))
        {
            var words = SameSize(was.Size, now.Size)
                ? $"here, its shape or its turn has changed: {Say.Size(now.Size)} as before, {Say.Count(was.Triangles, "triangle", "triangles")} and {Say.M(was.AreaM2)} m² then, {Say.N(now.Triangles)} and {Say.M(now.AreaM2)} m² now"
                : $"here, its shape or its turn has changed: {Say.Size(was.Size)} then, {Say.Size(now.Size)} now";
            return (DrawnState.Changed, s.Id, words + " — nothing is replaced", null);
        }
        var put = Put(MoveOf(was), now.Pivot);
        // Standing where this drawing puts it is enough, whatever put it there: a person who sent the line of an earlier reading leaves
        // what the surface remembers behind.
        if (SamePlace(s.Transform, put))
            return (DrawnState.Here, s.Id, "here, as drawn", null);
        var drawn = Vec3d.Distance(was.Drawn, now.Pivot);
        // Against Placed, which SITE ORIGIN moves with the surface, and never against Drawn, which it does not.
        if (SamePlace(s.Transform, was.Placed))
        {
            var locked = s.Locked || _project.Show.Locks.Any(l => string.Equals(l.Target, s.Id, StringComparison.Ordinal));
            return (DrawnState.Moved, s.Id, $"here, moved in the drawing by {Say.M(drawn)} m" + (locked ? "; it is locked" : ""),
                locked ? null : put.Position);
        }
        var byHand = Vec3d.Distance(s.Transform.Position, was.Placed.Position);
        return (DrawnState.ByHand, s.Id, (byHand > LengthM ? $"here, moved by hand by {Say.M(byHand)} m" : "here, turned or stretched by hand")
            + (drawn > LengthM ? $"; in the drawing it moved by {Say.M(drawn)} m" : ""), null);
    }

    private static string Named(List<Surface> on) => Say.Some([.. on.Select(s => $"'{s.Name}' ({s.Id})")]);

    /// <summary>What this drawing put here that it has no row for now, by the names of the files that did, whatever each version of it was
    /// called; nothing, unless something else of them is in it.</summary>
    private IEnumerable<GonePiece> GoneOf()
    {
        var files = _project.Stage.Surfaces.Where(IsOfThis).Select(s => s.Drawing!.File).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (files.Count > 0 && _kept is { Uuids: var known })
            files.UnionWith(_project.Stage.Surfaces.Where(s => s.Drawing is { } d && known.Contains(d.Uuid, StringComparer.OrdinalIgnoreCase)).Select(s => s.Drawing!.File));
        foreach (var s in _project.Stage.Surfaces)
        {
            if (s.Drawing is not { } d || _drawn.ContainsKey(d.Uuid) || !files.Contains(d.File))
                continue;
            if (Proposal.Bare.TryGetValue(d.Uuid, out var how))
            {
                yield return new GonePiece(s.Id, s.Name, $"on the stage from {DrawingWords.Shown(d.File)}, and in this drawing {how}: there is nothing of it to take in, nor to compare it with") { State = DrawnState.Changed };
                continue;
            }
            var still = d.Pieces.Count(Has);
            yield return new GonePiece(s.Id, s.Name, $"on the stage from {DrawingWords.Shown(d.File)}, and "
                + (still > 0 ? $"its layer is not in this drawing, which has {Say.N(still)} of its {Say.Count(d.Pieces.Length, "piece", "pieces")}" : "not in this drawing"));
        }
    }

    private string BeforeOf()
    {
        if (_here.Count == 0 || _project.Stage.Surfaces.Any(IsOfThis))
            return RemadeOf();
        var held = _here.Values.SelectMany(h => h).ToArray();
        var files = held.Select(s => DrawingWords.Shown(s.Drawing!.File)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return $"the stage already holds {Say.Count(held.Length, "surface", "surfaces")} from {Say.Some(files)}, and this drawing has none of what they are";
    }

    /// <summary>The layers that are here and hold new objects and none of those they were made of: what a program leaves that keeps its layers'
    /// identifiers and gives its objects new ones.</summary>
    private string RemadeOf()
    {
        var remade = Layers.Where(l => l.IsHere && _here[l.Layer.Uuid].TrueForAll(s => !s.Drawing!.Pieces.IsEmpty && !s.Drawing.Pieces.Any(Has))).Select(l => l.Layer.Number).ToHashSet();
        var made = remade.Count == 0 ? [] : Rows.Where(r => r.State == DrawnState.New && r.Row.Kind == DrawnKind.Piece && remade.Contains(r.Row.Layer)).ToArray();
        remade.IntersectWith(made.Select(r => r.Row.Layer));
        if (remade.Count == 0)
            return "";
        var on = remade.Order().SelectMany(n => _here[Layers[n - 1].Layer.Uuid]).ToList();
        var one = on.Count == 1;
        return $"{Named(on)} {(one ? "is here from a layer" : "are here from layers")} taken whole, and this drawing has none of the objects {(one ? "it was" : "they were")} made of: "
            + $"the {Say.Count(made.Length, "new object", "new objects")} in {(remade.Count == 1 ? "that layer" : "those layers")} would be laid over what is here";
    }

    /// <summary>What there is, in a line.</summary>
    public string Words { get; }

    private string WordsOf()
    {
        var kinds = Proposal.Rows.ToLookup(r => r.Kind);
        var (screens, pieces, projectors) = (kinds[DrawnKind.Screen].Count(), kinds[DrawnKind.Piece].Count(), kinds[DrawnKind.Projector].Count());
        var layers = kinds[DrawnKind.Piece].Select(r => r.Layer).Distinct().Count();
        var parts = new List<string>();
        if (Before.Length > 0)
            parts.Add(Before);
        if (FrameFault.Length > 0)
            parts.Add(FrameFault);
        if (ZeroNote.Length > 0)
            parts.Add(ZeroNote);
        parts.Add($"{Say.Count(screens, "screen", "screens")}, {Say.Count(pieces, "object", "objects")}{(pieces > 0 ? " in " + Say.Count(layers, "layer", "layers") : "")}, {Say.Count(projectors, "projector", "projectors")}");
        void Add(int n, string words)
        {
            if (n > 0)
                parts.Add(Say.N(n) + " " + words);
        }
        Add(CountOf(DrawnState.Here) + CountOf(DrawnState.InLayer), "here already");
        Add(CountOf(DrawnState.Moved), "moved in the drawing");
        var bare = Gone.Count(g => g.State == DrawnState.Changed);
        Add(CountOf(DrawnState.Changed) - bare, "with another shape than here");
        Add(CountOf(DrawnState.ByHand), "moved by hand");
        Add(CountOf(DrawnState.Copied), "here more than once");
        Add(bare, "here and in this drawing with nothing to take in");
        Add(CountOf(DrawnState.Gone), "here and not in this drawing");
        Add(CountOf(DrawnState.NotOffered), "not offered");
        parts.AddRange(Proposal.LeftOut);
        return string.Join("; ", parts);
    }

    /// <summary>How many rows, and surfaces this drawing has no row for, stand so.</summary>
    public int CountOf(DrawnState state) => _counts[(int)state];
}
