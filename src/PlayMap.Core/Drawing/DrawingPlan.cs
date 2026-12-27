using System.Collections.Immutable;
using System.Globalization;
using System.Runtime.CompilerServices;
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

    /// <summary>A surface that came from a drawing, whichever, and what of it this drawing has.</summary>
    private sealed record Held(Surface Surface, DrawnFrom From, DrawingKeys.Origin Origin)
    {
        public bool IsOfThis => Origin.IsOfThis;
    }

    private readonly DrawingKeys _keys;

    private readonly List<Held> _held = [];

    /// <summary>The surfaces made of a piece or a layer of this drawing, by its number.</summary>
    private readonly List<Surface>?[] _here;

    /// <summary>Where the first of those is held.</summary>
    private readonly int[] _firstHere;

    /// <summary>The layers taken whole, by the number of each piece that went into them. The pieces of one surface share a list of it alone.</summary>
    private readonly List<Surface>?[] _within;
    private readonly Project _project;

    /// <summary>The names of the files that put pieces of this drawing here, whatever each version of it was called; empty when none is here. A
    /// layer's identifier can be a template's, which every drawing made from it has, so a surface that this drawing shares no more than that with
    /// is its own only under its own file's name.</summary>
    private readonly HashSet<string> _files;

    /// <summary>The stage's record that this drawing is put by; null when there is none.</summary>
    private readonly DrawingZero? _kept;

    /// <summary>Whether that record is this drawing's own, and not one that shares a template's layers with it.</summary>
    private readonly bool _isOwn;
    private readonly int[] _counts = new int[Enum.GetValues<DrawnState>().Length];

    private DrawingPlan(DrawingProposal proposal, Project project)
    {
        Proposal = proposal;
        _project = project;
        _keys = proposal.Keys;
        (_here, _firstHere, _within) = (new List<Surface>?[_keys.Count], new int[_keys.Count], new List<Surface>?[_keys.Count]);
        foreach (var s in project.Stage.Surfaces)
        {
            if (s.Drawing is { } d)
                Hold(s, d);
        }
        _files = _held.Where(h => h.Origin.IsJoined || (h.IsOfThis && IsThisFile(h.From.File))).Select(h => h.From.File).ToHashSet(StringComparer.OrdinalIgnoreCase);
        (_kept, _isOwn) = KeptOf();
        if (_kept is { } own && _isOwn && _files.Count > 0)
            _files.UnionWith(own.Files.Append(own.File));
        (Frame, FrameFault) = FrameOf();
        Layers = [.. proposal.Layers.Select(l => Told(l, _keys.ObjectsOf(l.Number)))];
        Rows = [.. proposal.Rows.Select(Told)];
        Gone = [.. GoneOf()];
        Before = BeforeOf();
        ZeroNote = project.Stage.Site.IsSet && _kept is null && !_held.Exists(h => h.IsOfThis) && MayHaveBeenHere()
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

    /// <summary>Counts a surface under what it came from, where this drawing has it.</summary>
    private void Hold(Surface s, DrawnFrom d)
    {
        var alone = new List<Surface>(1) { s };
        var origin = _keys.OriginOf(d);
        if (origin.Own is var own and >= 0)
        {
            if (_here[own] is null)
                _firstHere[own] = _held.Count;
            Add(_here, own, alone);
        }
        foreach (var piece in origin.Pieces)
            Add(_within, piece, alone);
        _held.Add(new Held(s, d, origin));
    }

    /// <summary>One more surface for a number; a list of one is its surface's own, shared, and never written.</summary>
    private static void Add(List<Surface>?[] to, int key, List<Surface> alone)
    {
        if (to[key] is not { } on)
            to[key] = alone;
        else if (on.Count > 1)
            on.Add(alone[0]);
        else
            to[key] = [on[0], alone[0]];
    }

    /// <summary>True for what this drawing has, with something of it to take in or not.</summary>
    private bool Has(string uuid) => _keys.Has(uuid);

    private bool IsThisFile(string file) => string.Equals(file, Proposal.File, StringComparison.OrdinalIgnoreCase);

    /// <summary>The stage's record that says most of this drawing: its own before one that only shares layers with it, then the one that shares
    /// most, of equal ones the last taken from. Its own names a piece this drawing has, or besides a layer of it a file it was called.</summary>
    private (DrawingZero? Record, bool IsOwn) KeptOf()
    {
        DrawingZero? kept = null;
        var most = (IsOwn: false, Shared: 1);
        foreach (var d in _project.Stage.Drawings ?? [])
        {
            var shared = d.Uuids.Count(Has);
            var says = (shared > 0 && (d.IsNamed(Proposal.File) || _files.Any(d.IsNamed) || d.Uuids.Any(_keys.HasPiece)), shared);
            if (says.CompareTo(most) >= 0)
                (kept, most) = (d, says);
        }
        return (kept, most.IsOwn);
    }

    /// <summary>True where something was taken in that no record speaks for, so this drawing may have been: a surface of a drawing the stage kept
    /// none of, or a mesh named as a taking in names one, by this file's mark or with no record at all; where records have been let go; and where
    /// one is kept of a drawing of this name, which nothing in this one is known by.</summary>
    private bool MayHaveBeenHere()
    {
        var kept = _project.Stage.Drawings ?? [];
        bool Spoken(DrawnFrom d) => kept.Any(k => k.IsNamed(d.File) || k.Uuids.Contains(d.Uuid, StringComparer.OrdinalIgnoreCase));
        return kept.Length >= DrawingZero.Most || kept.Any(k => k.IsNamed(Proposal.File)) || _held.Exists(h => !Spoken(h.From))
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
    /// newest. Another drawing's stands as it was, though the two be made from one template.</summary>
    public ImmutableArray<DrawingZero> Keep(ImmutableArray<DrawingZero>? held, IEnumerable<TakenPiece> taken)
    {
        ArgumentNullException.ThrowIfNull(taken);
        var pieces = taken.ToArray();
        var own = _isOwn ? _kept : null;
        var from = pieces.SelectMany(t => t.Rows).Select(r => r.Layer).ToHashSet();
        // The layers they were taken from come first, so they are among the most that are kept, and leave half the room to pieces: a template's
        // layers are every drawing's made from it, and a piece is one's own. So a layer taken whole is known by its largest piece too. A drawing
        // none of whose layers can be known again is known by what else it holds: the pieces that were taken may be in no later one.
        string[] layers = [.. Proposal.Layers.OrderByDescending(l => from.Contains(l.Number)).Select(l => l.Uuid).Where(MvrScene.Names)];
        var uuids = layers.Take(DrawingZero.MostUuids / 2).Concat(pieces.SelectMany(t => new[] { t.Uuid, t.Rows[0].Uuid })).Concat(own?.Uuids ?? []).Concat(layers)
            .Concat(Proposal.Layers.Any(l => MvrScene.Names(l.Uuid)) ? [] : Proposal.Rows.Select(r => r.Uuid))
            .Where(MvrScene.Names).Distinct(StringComparer.OrdinalIgnoreCase).Take(DrawingZero.MostUuids);
        var here = _held.Select(h => h.From.File).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // A name the record has let go comes first again, so it is still the first to go.
        IEnumerable<string> names = own is null ? _files : [.. _files.Where(f => !own.IsNamed(f)), .. own.Files, own.File];
        var files = names.Where(f => here.Contains(f) && !IsThisFile(f)).Distinct(StringComparer.OrdinalIgnoreCase).TakeLast(DrawingZero.MostFiles);
        return [.. (held ?? []).Where(d => own is null || d.File != own.File || !d.Uuids.SequenceEqual(own.Uuids)).TakeLast(DrawingZero.Most - 1),
            new DrawingZero(Proposal.File, PlaceOf(Vec3d.Zero)) { Uuids = [.. uuids], Files = [.. files] }];
    }

    private (StageMove Frame, string Fault) FrameOf()
    {
        Surface? first = null;
        var frame = _kept is { Zero: var zero } ? new StageMove(Mat3d.FromRotationVector(zero.Rotation), zero.Position) : StageMove.None;
        // A layer's identifier may be a template's: with a record of its own, a drawing is put by what is known to be its own.
        foreach (var (s, d, _) in _held.Where(h => h.IsOfThis && (!_isOwn || h.Origin.IsJoined || _files.Contains(h.From.File) || _kept!.IsNamed(h.From.File))))
        {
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
        var key = _keys.Of(row);
        var (on, whole) = (_here[key], _within[key]);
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
        return new PlannedRow(row, DrawnState.InLayer, whole.Count == 1 ? whole[0].Id : "", WithTheWhole(whole, row.Layer));
    }

    /// <summary>The last words said of a row that is here in a layer: what the next row says too, in a layer of thousands.</summary>
    private (List<Surface> Whole, int Layer, string Words) _withTheWhole = ([], 0, "");

    private string WithTheWhole(List<Surface> whole, int layer)
    {
        var (last, of, words) = _withTheWhole;
        if (of == layer && (ReferenceEquals(last, whole) || last.SequenceEqual(whole, ReferenceEqualityComparer.Instance)))
            return words;
        var own = layer >= 1 && layer <= Layers.Length && _here[_keys.Of(Layers[layer - 1].Layer)] is { } on && whole.Exists(on.Contains);
        words = $"here with the whole of {(own ? "its layer" : "the layer it was in")}, on {Named(whole)}";
        _withTheWhole = (whole, layer, words);
        return words;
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
            var key = _keys.Of(row);
            if (_here[key] is not null)
                alone++;
            else if (_within[key] is not null)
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
        if (_here[_keys.Of(layer)] is { } on)
        {
            // Against what went into the surface, and not against what the layer holds now: an object drawn in since is told by its own row.
            var since = rows.Length == 0 ? "" : $"; {Say.Count(rows.Length, "object drawn in it is", "objects drawn in it are")} not in that surface";
            rows = [.. _held[_firstHere[_keys.Of(layer)]].Origin.Pieces.Select(_keys.RowOf).OfType<DrawingRow>().Where(r => r.Facts is not null)];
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

    /// <summary>What this drawing put here that it has no row for now, by the names of the files that did; nothing, unless something else of them
    /// is in it.</summary>
    private IEnumerable<GonePiece> GoneOf()
    {
        foreach (var (s, d, _) in _held.Where(h => _files.Contains(h.From.File) && !_keys.IsDrawn(h.Origin.Own)))
        {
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
        if (_held.Count == 0 || _held.Exists(h => h.IsOfThis))
            return RemadeOf();
        var files = _held.Select(h => DrawingWords.Shown(h.From.File)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return $"the stage already holds {Say.Count(_held.Count, "surface", "surfaces")} from {Say.Some(files)}, and this drawing has none of what they are";
    }

    /// <summary>The layers that are here and hold new objects and none of those they were made of: what a program leaves that keeps its layers'
    /// identifiers and gives its objects new ones.</summary>
    private string RemadeOf()
    {
        var kept = _held.Where(h => h.From.Pieces.IsEmpty || h.Origin.HasPiece).Select(h => h.Surface).ToHashSet(ReferenceEqualityComparer.Instance);
        var remade = Layers.Where(l => l.IsHere && !_here[_keys.Of(l.Layer)]!.Exists(kept.Contains)).Select(l => l.Layer.Number).ToHashSet();
        var made = remade.Count == 0 ? [] : Rows.Where(r => r.State == DrawnState.New && r.Row.Kind == DrawnKind.Piece && remade.Contains(r.Row.Layer)).ToArray();
        remade.IntersectWith(made.Select(r => r.Row.Layer));
        if (remade.Count == 0)
            return "";
        var on = remade.Order().SelectMany(n => _here[_keys.Of(Layers[n - 1].Layer)]!).ToList();
        var one = on.Count == 1;
        return $"{Named(on)} {(one ? "is here from a layer" : "are here from layers")} taken whole, and this drawing has none of the objects {(one ? "it was" : "they were")} made of: "
            + $"the {Say.Count(made.Length, "new object", "new objects")} in {(remade.Count == 1 ? "that layer" : "those layers")} would be laid over what is here";
    }

    /// <summary>What there is, in a line.</summary>
    public string Words { get; }

    private string WordsOf()
    {
        var (screens, pieces, projectors, layers) = (_keys.Screens, _keys.Pieces, _keys.Projectors, _keys.LayersOfPieces);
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

/// <summary>What of a proposal is asked for each time it is told against a stage, worked out once: a number for every UUID its layers and rows
/// have, and what each surface came from in those numbers, so that telling thousands of rows again looks nothing up by its letters. For any
/// number of threads: what it answers does not change.</summary>
internal sealed class DrawingKeys
{
    private readonly Dictionary<string, int> _numbers;
    private readonly int[] _ofRow;
    private readonly int[] _ofLayer;
    private readonly bool[] _drawn;
    private readonly DrawingRow?[] _rows;
    private readonly ILookup<int, DrawingRow> _objects;
    private readonly IReadOnlyDictionary<string, string> _bare;

    /// <summary>By the record a surface keeps, which is another one when anything in it is; gone with it.</summary>
    private readonly ConditionalWeakTable<DrawnFrom, Origin> _origins = new();

    /// <summary>What this drawing has of what a surface came from.</summary>
    /// <param name="Own">The number of the piece or the layer it is; −1 for one this drawing does not have.</param>
    /// <param name="Pieces">The pieces that went into it, by their numbers, each once whatever a line wrote in the record.</param>
    /// <param name="HasPiece">This drawing has one of its pieces, with something to take in or not.</param>
    /// <param name="IsJoined">It has that, or the piece the surface is: more than a layer's identifier, which two drawings made from one template
    /// share.</param>
    /// <param name="IsOfThis">It has that, or the layer the surface is.</param>
    public sealed record Origin(int Own, int[] Pieces, bool HasPiece, bool IsJoined, bool IsOfThis);

    public DrawingKeys(DrawingProposal proposal)
    {
        _numbers = new(proposal.Rows.Length + proposal.Layers.Length, StringComparer.OrdinalIgnoreCase);
        int Number(string uuid)
        {
            if (!_numbers.TryGetValue(uuid, out var n))
                _numbers[uuid] = n = _numbers.Count;
            return n;
        }
        _ofLayer = [.. proposal.Layers.Select(l => Number(l.Uuid))];
        _ofRow = [.. proposal.Rows.Select(r => Number(r.Uuid))];
        (_drawn, _rows) = (new bool[_numbers.Count], new DrawingRow?[_numbers.Count]);
        foreach (var (at, layer) in proposal.Layers.Index())
            _drawn[_ofLayer[at]] |= MvrScene.Names(layer.Uuid);
        foreach (var (at, row) in proposal.Rows.Index())
        {
            if (row.Kind != DrawnKind.Projector && MvrScene.Names(row.Uuid))
                (_drawn[_ofRow[at]], _rows[_ofRow[at]]) = (true, row);
        }
        _bare = proposal.Bare;
        _objects = proposal.Rows.Where(r => r.Kind == DrawnKind.Piece).ToLookup(r => r.Layer);
        Screens = proposal.Rows.Count(r => r.Kind == DrawnKind.Screen);
        Projectors = proposal.Rows.Count(r => r.Kind == DrawnKind.Projector);
        Pieces = proposal.Rows.Length - Screens - Projectors;
    }

    /// <summary>How many UUIDs have a number, from none.</summary>
    public int Count => _drawn.Length;

    public int Screens { get; }

    public int Pieces { get; }

    public int Projectors { get; }

    /// <summary>The layers that hold an object.</summary>
    public int LayersOfPieces => _objects.Count;

    /// <summary>The number of a UUID; −1 for one this drawing does not have.</summary>
    public int Of(string uuid) => _numbers.TryGetValue(uuid, out var n) ? n : -1;

    public int Of(DrawingRow row) => _ofRow[row.Number - 1];

    public int Of(DrawnLayer layer) => _ofLayer[layer.Number - 1];

    /// <summary>True for a layer, a screen or an object that a surface can come from. What is no UUID is none: two drawings that share nothing
    /// else may both have it.</summary>
    public bool IsDrawn(int key) => key >= 0 && _drawn[key];

    /// <summary>The screen or object a surface can come from; null for a layer and for what is none.</summary>
    public DrawingRow? RowOf(int key) => key >= 0 ? _rows[key] : null;

    /// <summary>True for what this drawing has, with something of it to take in or not.</summary>
    public bool Has(string uuid) => IsDrawn(Of(uuid)) || _bare.ContainsKey(uuid);

    /// <summary>The same for a screen or an object alone.</summary>
    public bool HasPiece(string uuid) => RowOf(Of(uuid)) is not null || _bare.ContainsKey(uuid);

    public Origin OriginOf(DrawnFrom from) => _origins.GetValue(from, Find);

    private Origin Find(DrawnFrom from)
    {
        var own = Of(from.Uuid);
        var has = from.Pieces.Any(Has);
        return new Origin(own, [.. from.Pieces.Select(Of).Where(n => n >= 0).Distinct()], has, has || HasPiece(from.Uuid), has || Has(from.Uuid));
    }

    /// <summary>The objects of a layer, by its number.</summary>
    public IEnumerable<DrawingRow> ObjectsOf(int layer) => _objects[layer];
}
