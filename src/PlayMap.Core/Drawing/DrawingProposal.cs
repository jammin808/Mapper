using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using PlayMap.Core.Numerics;

namespace PlayMap.Core.Drawing;

public enum DrawnKind
{
    Screen,
    Piece,
    Projector,
}

/// <summary>A row of a proposal, numbered from one: a screen, an object or a projector as the drawing has it. Its number stays while the
/// proposal does, whatever is taken in from it.</summary>
public sealed record DrawingRow(int Number, DrawnKind Kind, string Uuid, string Name, int Layer)
{
    public string Group { get; init; } = "";

    /// <summary>What it says it shows or is, in words; never opened.</summary>
    public string Source { get; init; } = "";

    public IReadOnlyList<PlacedShape> Shapes { get; init; } = [];

    /// <summary>What it measures in the drawing; null for a projector and for a piece that is not offered.</summary>
    public DrawnFacts? Facts { get; init; }

    /// <summary>A projector's place in the drawing, in the stage's axes and metres.</summary>
    public Vec3d Place { get; init; }

    /// <summary>Why it is not offered ("" when it is).</summary>
    public string Fault { get; init; } = "";

    /// <summary>Its name as it may be shown and given to a surface: one line, never empty.</summary>
    public string Title { get; init; } = "";
}

/// <summary>What a drawing offers, read and measured, with no shape held: its rows and layers, and what it has that is not offered. It
/// changes nothing and knows nothing of the project (<see cref="DrawingPlan"/> tells it against one). Immutable.</summary>
/// <param name="Hash">The file's SHA-256, lower-case hexadecimal.</param>
/// <param name="File">The file's name, never its folder, as it may be shown.</param>
public sealed record DrawingProposal(string Hash, string File, ImmutableArray<DrawingRow> Rows, ImmutableArray<DrawnLayer> Layers)
{
    private const int MarkLetters = 8;

    /// <summary>What it has that is not offered, a sentence's part each.</summary>
    public ImmutableArray<string> LeftOut { get; init; } = [];

    /// <summary>What it has and gives nothing of to take in, by UUID, each with how it stands there in words (<see cref="MvrScene.Bare"/>).</summary>
    public IReadOnlyDictionary<string, string> Bare { get; init; } = new Dictionary<string, string>();

    private DrawingKeys? _keys;

    /// <summary>What it is asked for each time it is told; the same whoever makes it first.</summary>
    internal DrawingKeys Keys => Volatile.Read(ref _keys) ?? Made();

    private DrawingKeys Made()
    {
        var keys = new DrawingKeys(this);
        Volatile.Write(ref _keys, keys);
        return keys;
    }

    /// <summary>What a line that takes something in names the proposal by, so that it can only mean this one.</summary>
    public string Mark => Hash[..MarkLetters];

    /// <summary>A name from a drawing, or of its file, as it may be shown: at most 80 characters on one line.</summary>
    public static string Shown(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return DrawingWords.Shown(name);
    }

    /// <summary>The hash a drawing's file is known by. A file larger than a drawing may be is refused before a byte of it is read.</summary>
    public static string HashOf(Stream stream, string file, DrawingLimits? limits = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        limits ??= DrawingLimits.Default;
        if (stream.Length > limits.FileBytes)
            throw new DrawingRefusedException(string.Create(CultureInfo.InvariantCulture, $"{DrawingWords.Shown(file)} is {stream.Length:N0} bytes — a drawing is at most {limits.FileBytes:N0}"));
        stream.Position = 0;
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[1 << 20];
        for (var n = stream.Read(buffer); n > 0; n = stream.Read(buffer))
        {
            ct.ThrowIfCancellationRequested();
            sha.AppendData(buffer, 0, n);
        }
        return Convert.ToHexStringLower(sha.GetHashAndReset());
    }

    /// <summary>Reads and measures the drawing in <paramref name="stream"/>, which must seek and not change meanwhile: screens first, then
    /// each layer's objects with the largest first (a wall, in a drawing that names nothing), then the projectors.</summary>
    public static DrawingProposal Read(Stream stream, string file, DrawingLimits? limits = null, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(file);
        var hash = HashOf(stream, file, limits, ct);
        using var archive = MvrArchive.Open(stream, file, limits, ct);
        var scene = MvrScene.Read(archive.ReadScene(ct), file, limits, ct);
        var shapes = new DrawingShapes(archive, limits);
        var pieces = new List<DrawingRow>();
        foreach (var piece in scene.Pieces)
        {
            var row = new DrawingRow(0, piece.IsScreen ? DrawnKind.Screen : DrawnKind.Piece, piece.Uuid, piece.Name, piece.Layer)
            {
                Group = DrawingWords.Shown(piece.Group),
                Source = DrawingWords.Shown(piece.Source, 200),
                Shapes = piece.Shapes,
                Fault = piece.Fault,
            };
            if (piece.Fault.Length == 0)
            {
                try
                {
                    row = row with { Facts = shapes.Measure(piece.Shapes, ct) };
                }
                catch (FormatException ex) when (ex is not DrawingRefusedException)
                {
                    row = row with { Fault = ex.Message, Shapes = [] };
                }
            }
            pieces.Add(row);
            progress?.Report((double)pieces.Count / scene.Pieces.Count);
        }
        ct.ThrowIfCancellationRequested();
        var ordered = pieces.OrderBy(r => r.Kind).ThenBy(r => r.Layer).ThenByDescending(Face).Concat(scene.Projectors.Select(p =>
            new DrawingRow(0, DrawnKind.Projector, p.Uuid, p.Name, p.Layer)
            {
                Source = DrawingWords.Shown(p.Source, 200),
                Place = DrawnMatrix.ToStage(p.Place),
                Fault = p.Fault,
            }));
        return new DrawingProposal(hash, DrawingWords.Shown(file),
            [.. ordered.Select((r, i) => r with { Number = i + 1, Title = Title(r, i + 1) })],
            [.. scene.Layers.Select(l => l with { Name = l.Name.Trim().Length > 0 ? DrawingWords.Shown(l.Name.Trim()) : "Layer " + Say.N(l.Number) })])
        {
            LeftOut = [.. LeftOutOf(scene, archive.InFolders)],
            Bare = scene.Bare,
        };
    }

    private static string Title(DrawingRow r, int number)
    {
        var name = r.Name.Trim();
        return name.Length > 0 ? DrawingWords.Shown(name)
            : (r.Kind switch { DrawnKind.Screen => "Screen ", DrawnKind.Projector => "Projector ", _ => "Piece " }) + Say.N(number);
    }

    /// <summary>The largest face of its box: a wall stands before a long truss.</summary>
    private static double Face(DrawingRow r) => r.Facts is not { Size: var s } ? -1 : Math.Max(s.X * s.Y, Math.Max(s.Y * s.Z, s.X * s.Z));

    private static IEnumerable<string> LeftOutOf(MvrScene scene, int inFolders)
    {
        // Most first; a node's name is a stranger's, and there may be any number of them.
        const int Named = 6;
        var kinds = scene.NotOffered.OrderByDescending(k => k.Value).ThenBy(k => k.Key, StringComparer.Ordinal).ToArray();
        foreach (var (kind, count) in kinds.Take(Named))
        {
            var one = kind == "FocusPoint" ? "focus point" : DrawingWords.Shown(kind, 40).ToLowerInvariant();
            yield return Say.Count(count, one, one == "truss" ? "trusses" : one + "s") + ": not taken in here";
        }
        if (kinds.Length > Named)
            yield return Say.Count(kinds.Length - Named, "more kind of node", "more kinds of node") + ": not taken in here";
        if (scene.ScreensWithNoShape > 0)
            yield return Say.Count(scene.ScreensWithNoShape, "screen", "screens") + " with no shape in the file";
        if (scene.ObjectsWithNoShape > 0)
            yield return Say.Count(scene.ObjectsWithNoShape, "object", "objects") + " with no shape in the file";
        if (inFolders > 0)
            yield return Say.Count(inFolders, "file", "files") + " in folders inside it: not used";
    }
}
