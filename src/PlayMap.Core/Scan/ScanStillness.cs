using System.Globalization;
using PlayMap.Core.Numerics;
using PlayMap.Core.Threading;

namespace PlayMap.Core.Scan;

/// <summary>
/// Whether the camera and a projector stood still while its patterns ran, from one picture shown before the first pattern and again after the
/// last: the answer (<see cref="ScanStillness.Still"/>, <see cref="ScanStillness.Moved"/>, <see cref="ScanStillness.Changed"/> or
/// <see cref="ScanStillness.Unchecked"/>), how far the picture moved and the least move that would have been called one, in the camera's pixels
/// and in the projector's, how many tiles were asked and how many were found again, and, when nothing could be asked, why.
/// </summary>
public sealed record StillnessReading(string Answer, double CameraPx, double ProjectorPx, double LeastProjectorPx, int Asked, int Found, string Why)
{
    /// <summary>A pair that could not be compared, and why.</summary>
    public static StillnessReading NotChecked(string why) => new(ScanStillness.Unchecked, 0, 0, 0, 0, 0, why);

    /// <summary>The answer the scan rests on is in doubt: something moved, or the picture is not the one it was.</summary>
    public bool InDoubt => Answer is ScanStillness.Moved or ScanStillness.Changed;

    /// <summary>A stretch of the scan these two pictures say nothing of, in words of its own ("" when there is none).</summary>
    public string Beside { get; init; } = "";

    /// <summary>What a person reads: what moved and how far, what was not checked and why; of a camera so coarse that a move past
    /// <see cref="ScanStillness.CoarsePx"/> could pass unseen, that; "" when nothing moved. The pixels are the projector's.</summary>
    public string Words => InDoubt ? ScanStillness.WordsOf(Answer, ProjectorPx, "the projector") : string.Join("; ", ((string[])
    [
        Answer == ScanStillness.Unchecked ? "whether anything moved was not checked" + (Why.Length > 0 ? ": " + Why : "")
            : LeastProjectorPx <= ScanStillness.CoarsePx ? "" : string.Create(CultureInfo.InvariantCulture,
                $"nothing moved that this camera could see: a move under about {LeastProjectorPx:0.0} px would not show"),
        Beside,
    ]).Where(w => w.Length > 0));
}

/// <summary>
/// The columns of a scan are read before its rows. A camera or a projector knocked in between leaves two halves that fit each other well and
/// put the projector pixels wrong, and nothing in the pairs shows it. So one picture with edges both ways is shown before the first pattern
/// and again after the last, and the second is laid on the first tile by tile.
///
/// The two are laid on each other twice over. As they are, they show a camera that moved: the wall and the light on it went together. But a
/// wall with a picture of its own, bricks or paint, stands where it stood when the projector alone moved, and a tile holds on to it; so
/// they are laid again with the wall taken out, each pixel as the share it has of the way from the scan's black to its white. The paint
/// falls out of that whatever the room's light, the exposure or the camera's curve, and what is left is the projector's light. The larger
/// of the two moves is the answer.
///
/// A tile is matched by its own likeness, its brightness and contrast taken out, so a lamp, an exposure that drifts or a flicker moves
/// nothing; and the answer is one smooth shift laid through all the tiles, so somebody in part of the picture moves nothing, and tiles that
/// lean this way and that, as a changed lamp or focus leaves them, are not taken for a move because each leans a little. What the two
/// pictures cannot tell is said (<see cref="Unchecked"/>) and never passed as still.
///
/// Not seen: a move under the mark; the camera and the projector moved together, which leaves the light where the camera saw it; a knock that
/// sprang back before the second picture.
/// </summary>
public static class ScanStillness
{
    public const string Still = "still", Moved = "moved", Changed = "changed", Unchecked = "unchecked";

    /// <summary>A move past this many projector pixels is worth a word when the camera is too coarse to see it: grade A promises as much.</summary>
    public const double CoarsePx = 1;

    /// <summary>The marks a move is called one from: half a projector pixel, and never less than the camera can tell from a stand that
    /// trembles, which is a third of a camera pixel in the mean of a few pictures and half of one in a single picture.</summary>
    public const double MarkProjectorPx = 0.5, MarkCameraPx = 1 / 3.0, MarkCameraPxOfOne = 0.5;

    /// <summary>How many tiles must have something to ask, and what share of them must be found again.</summary>
    public const int LeastTiles = 6;
    private const double LeastFound = 0.5;

    /// <summary>What share of a tile must have been decoded for it to be asked; and, with the wall taken out, what share of it must stand out
    /// from the black by <see cref="LeastWay"/>, for a pixel that does not is the same in both pictures and stands still in them.</summary>
    private const double LeastDecoded = 0.5, LeastLit = 0.9;

    /// <summary>The way from black to white a pixel's share is taken of (levels): what marks that stand out by
    /// <see cref="LeastSpread"/> need. The whole way is <see cref="Whole"/> levels, and a share is let go a little past either end.</summary>
    private const float LeastWay = 2 * (float)LeastSpread, Whole = 200, Past = 0.3f;

    /// <summary>The smooth shift is read near the largest of its lengths over the tiles: a camera that turned about its own axis has a place
    /// that did not move.</summary>
    private const double Near = 0.95;

    /// <summary>Tiles nearer the smooth shift than this many times their middle distance from it have their say, and never less than so many
    /// pixels; the shift is laid anew so many times; and how firmly its slopes are held to none where the tiles do not span the picture.</summary>
    private const double Leaning = 2.5, LeastLeaning = 0.03, HeldLevel = 0.02;
    private const int Layings = 15;

    /// <summary>How many tiles lie across the picture, and the least one measures (camera pixels).</summary>
    private const int TilesAcross = 27, LeastTile = 24;

    /// <summary>A tile holds on to its marks when they stand out by this many levels, and when their weaker direction carries this share of the
    /// mean of the two: along a single straight edge a tile slides, on a scan where nothing moved.</summary>
    private const double LeastSpread = 6, LeastBothWays = 0.1;

    /// <summary>A tile is found again when it is this like what it was.</summary>
    private const double LeastLikeness = 0.8;

    /// <summary>The marks repeat across the picture. Of places as like as the best by this much, the nearest is where the tile went.</summary>
    private const double AsLike = 0.05;

    /// <summary>How far a tile is looked for, in pixels of the picture made small for it; and the picture's outermost pixels, whose tiles leave
    /// it at the least move and are not asked.</summary>
    private const int Search = 12, Rim = 4;

    /// <summary>What a finished scan's words begin with where they tell what of this was not seen.</summary>
    private const string Marker = "standing still: ";

    private const int MostSteps = 12;
    private const double LongestStep = 3, SmallestStep = 0.003;

    /// <summary>A move, or a picture that is not the one it was, in words. Which of the two devices moved the pictures do not say.</summary>
    /// <param name="projector">Which projector it may have been.</param>
    public static string WordsOf(string answer, double projectorPx, string projector) => answer == Moved
        ? string.Create(CultureInfo.InvariantCulture, $"the camera or {projector} moved about {projectorPx:0.0} px while the patterns ran")
        : "the picture changed while the patterns ran: something moved a long way, or stood in the light";

    /// <summary>What nobody could judge, as a finished scan says it ("" when all of it was judged): said, never passed as still.</summary>
    /// <param name="unjudged">In words (<see cref="StillnessReading.Words"/>).</param>
    public static string Told(string unjudged)
    {
        ArgumentNullException.ThrowIfNull(unjudged);
        return unjudged.Length > 0 ? Marker + unjudged : "";
    }

    /// <summary>The same read from a finished scan's words ("" when they say nothing of it).</summary>
    public static string In(string words)
    {
        ArgumentNullException.ThrowIfNull(words);
        var at = words.IndexOf(Marker, StringComparison.Ordinal);
        if (at < 0)
            return "";
        var end = new[] { "; taken as given: ", "; in doubt: ", ". " }.Select(e => words.IndexOf(e, at, StringComparison.Ordinal)).Where(e => e > at).DefaultIfEmpty(words.Length).Min();
        return words[at..end].TrimEnd('.');
    }

    /// <summary>The mean of pictures of one size, which is what a trembling stand is judged by.</summary>
    public static float[] Mean(IReadOnlyList<byte[]> pictures)
    {
        ArgumentNullException.ThrowIfNull(pictures);
        ArgumentOutOfRangeException.ThrowIfZero(pictures.Count);
        var mean = new float[pictures[0].Length];
        foreach (var picture in pictures)
        {
            if (picture.Length != mean.Length)
                throw new ArgumentException("The pictures are not all of one size.", nameof(pictures));
            for (var k = 0; k < mean.Length; k++)
                mean[k] += picture[k];
        }
        for (var k = 0; k < mean.Length; k++)
            mean[k] /= pictures.Count;
        return mean;
    }

    /// <summary>Lays the picture taken after the patterns on the one taken before them, where the scan decoded (<paramref name="map"/>).</summary>
    /// <param name="single">Each end is one picture and not the mean of a few.</param>
    public static StillnessReading Compare(float[] before, float[] after, CorrespondenceMap map, bool single)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        ArgumentNullException.ThrowIfNull(map);
        var pixels = map.Width * map.Height;
        if (before.Length != pixels || after.Length != pixels)
            return StillnessReading.NotChecked("the picture before or after the patterns is not of the scan's size");
        var step = Step(map);
        var (seen, light) = step > 0 ? (AsSeen(before, after, map), AsLight(before, after, map)) : default;
        if (seen.Asked < LeastTiles && light.Asked < LeastTiles)
            return StillnessReading.NotChecked("the camera sees too little of the projector's picture, or sees it too small or too dark") with { Asked = seen.Asked };
        var mark = Math.Max(single ? MarkCameraPxOfOne : MarkCameraPx, MarkProjectorPx / step);
        var most = light.Moved > seen.Moved ? light : seen;
        if (most.Moved > mark)
            return new StillnessReading(Moved, most.Moved, most.Moved * step, mark * step, most.Asked, most.Found, "");
        // The light alone says whether the picture is still the one it was, where enough of it stands out from the wall: a lamp changes how a
        // wall looks, and a wall looks the same without its light.
        var by = light.Asked >= Math.Max(LeastTiles, LeastFound * seen.Asked) ? light : seen;
        return by.Holds ? new StillnessReading(Still, most.Moved, most.Moved * step, mark * step, by.Asked, by.Found, "")
            : new StillnessReading(Changed, 0, 0, mark * step, by.Asked, by.Found, "");
    }

    /// <summary>What two pictures laid on each other say: how many tiles were asked and found, and how far the smooth shift through them goes
    /// (camera pixels; 0 when too few were found to say).</summary>
    private readonly record struct Laid(int Asked, int Found, double Moved)
    {
        public bool Holds => Asked >= LeastTiles && Found >= LeastFound * Asked;
    }

    /// <summary>The two pictures as the camera took them.</summary>
    private static Laid AsSeen(float[] before, float[] after, CorrespondenceMap map) =>
        Lay(before, after, map, [.. map.Flags.Select(f => (f & DecodeStatus.Valid) != 0)], LeastDecoded);

    /// <summary>The two pictures with the wall taken out of them; nothing when the scan kept no white picture.</summary>
    private static Laid AsLight(float[] before, float[] after, CorrespondenceMap map)
    {
        if (map.White is not { } white)
            return default;
        // The black is the white less what the scan found the projector to add.
        Picture Smooth(float[] levels) => new Picture(levels, map.Width, map.Height).Smoothed();
        var way = Smooth(map.Contrast).Levels;
        var black = Smooth([.. white.Select((w, k) => w - map.Contrast[k])]).Levels;
        float[] Shares(float[] picture)
        {
            var shares = Smooth(picture).Levels;
            for (var k = 0; k < shares.Length; k++)
                shares[k] = way[k] < LeastWay ? 0 : Math.Clamp((shares[k] - black[k]) / way[k], -Past, 1 + Past) * Whole;
            return shares;
        }
        return Lay(Shares(before), Shares(after), map, [.. way.Select(w => w >= LeastWay)], LeastLit);
    }

    private static Laid Lay(float[] before, float[] after, CorrespondenceMap map, bool[] has, double least)
    {
        var pair = new Pair(before, after, map, has, least);
        var tiles = pair.Read();
        var laid = new Laid(tiles.Count(t => t.Asked), tiles.Count(t => t.Found), 0);
        return laid.Holds ? laid with { Moved = Length(tiles, pair.Across) } : laid;
    }

    /// <summary>How far one smooth shift through the found tiles goes: along each axis a level and two slopes, laid again and again with each
    /// tile's say the less the further it stands from the last.</summary>
    /// <param name="across">How many tiles lie in a row.</param>
    private static double Length(Tile[] tiles, int across)
    {
        (Vec3d At, double Dx, double Dy)[] found = [.. tiles.Index().Where(t => t.Item.Found)
            .Select(t => (new Vec3d(1, (t.Index % across + 0.5) / across - 0.5, (t.Index / across + 0.5) / across - 0.5 * tiles.Length / (across * across)), t.Item.Dx, t.Item.Dy))];
        static double Middle(IEnumerable<double> values)
        {
            double[] sorted = [.. values.Order()];
            return sorted[(sorted.Length - 1) / 2];
        }
        var x = new Vec3d(Middle(found.Select(t => t.Dx)), 0, 0);
        var y = new Vec3d(Middle(found.Select(t => t.Dy)), 0, 0);
        double Off((Vec3d At, double Dx, double Dy) t) => Math.Sqrt(Square(t.Dx - Vec3d.Dot(x, t.At)) + Square(t.Dy - Vec3d.Dot(y, t.At)));
        for (var laying = 0; laying < Layings; laying++)
        {
            var near = Math.Max(LeastLeaning, Leaning * Middle(found.Select(Off)));
            var normal = new DenseMatrix(3, 3);
            double[] alongX = [0, 0, 0], alongY = [0, 0, 0];
            foreach (var t in found)
            {
                var say = 1 / Square(1 + Square(Off(t) / near));
                double[] at = [t.At.X, t.At.Y, t.At.Z];
                for (var i = 0; i < 3; i++)
                {
                    for (var j = 0; j < 3; j++)
                        normal[i, j] += say * at[i] * at[j];
                    alongX[i] += say * at[i] * t.Dx;
                    alongY[i] += say * at[i] * t.Dy;
                }
            }
            normal[1, 1] += HeldLevel * normal[0, 0];
            normal[2, 2] += HeldLevel * normal[0, 0];
            double[] nextX = [0, 0, 0], nextY = [0, 0, 0];
            if (!LinearSolve.TryCholesky(normal, alongX, nextX) || !LinearSolve.TryCholesky(normal, alongY, nextY))
                break;
            (x, y) = (new Vec3d(nextX[0], nextX[1], nextX[2]), new Vec3d(nextY[0], nextY[1], nextY[2]));
        }
        double[] lengths = [.. found.Select(t => Math.Sqrt(Square(Vec3d.Dot(x, t.At)) + Square(Vec3d.Dot(y, t.At)))).Order()];
        return lengths[(int)(Near * (lengths.Length - 1))];
    }

    private static double Square(double v) => v * v;

    /// <summary>How many projector pixels one camera pixel spans, by the middle of the decode's steps; 0 when it has none. A quick scan reads
    /// whole projector pixels, so a step is taken over many of the camera's: between neighbours it would be none or one.</summary>
    private static double Step(CorrespondenceMap map)
    {
        const int Every = 5, Reach = 16;
        var steps = new List<double>();
        for (var y = 0; y + Reach < map.Height; y += Every)
        {
            for (var x = 0; x + Reach < map.Width; x += Every)
            {
                if (!map.IsValid(x, y))
                    continue;
                var k = y * map.Width + x;
                foreach (var next in (ReadOnlySpan<int>)[k + Reach, k + Reach * map.Width])
                {
                    if ((map.Flags[next] & DecodeStatus.Valid) == 0)
                        continue;
                    double dx = map.ProjectorX[next] - map.ProjectorX[k], dy = map.ProjectorY[next] - map.ProjectorY[k];
                    var length = Math.Sqrt(dx * dx + dy * dy) / Reach;
                    if (double.IsFinite(length))
                        steps.Add(length);
                }
            }
        }
        if (steps.Count == 0)
            return 0;
        steps.Sort();
        return steps[steps.Count / 2];
    }

    private readonly record struct Tile(bool Asked, bool Found, double Dx, double Dy);

    /// <summary>A picture at one size.</summary>
    private readonly record struct Picture(float[] Levels, int Width, int Height)
    {
        /// <summary>The picture at half its size, each pixel the mean of four.</summary>
        public Picture Halved()
        {
            int from = Width, w = Width / 2, h = Height / 2;
            var levels = Levels;
            var half = new float[w * h];
            Parallel.For(0, h, Compute.Options, y =>
            {
                for (var x = 0; x < w; x++)
                {
                    var k = 2 * y * from + 2 * x;
                    half[y * w + x] = (levels[k] + levels[k + 1] + levels[k + from] + levels[k + from + 1]) / 4;
                }
            });
            return new Picture(half, w, h);
        }

        /// <summary>The picture smoothed by 1 2 1 each way, so that a slope between two pixels is one the light has.</summary>
        public Picture Smoothed()
        {
            int w = Width, h = Height;
            var levels = Levels;
            var smooth = new float[levels.Length];
            Parallel.For(0, h, Compute.Options, () => new float[w], (y, _, row) =>
            {
                int up = Math.Max(0, y - 1) * w, at = y * w, down = Math.Min(h - 1, y + 1) * w;
                for (var x = 0; x < w; x++)
                    row[x] = (levels[up + x] + 2 * levels[at + x] + levels[down + x]) / 4;
                for (var x = 0; x < w; x++)
                    smooth[at + x] = (row[Math.Max(0, x - 1)] + 2 * row[x] + row[Math.Min(w - 1, x + 1)]) / 4;
                return row;
            }, _ => { });
            return new Picture(smooth, w, h);
        }
    }

    /// <summary>The two pictures and what is made of them once for every tile.</summary>
    private sealed class Pair
    {
        private readonly bool[] _has;
        private readonly double _least;
        private readonly Picture _before, _after, _smallBefore, _smallAfter;
        private readonly int _tile, _scale;

        /// <param name="has">The pixels a tile can be asked by.</param>
        /// <param name="least">What share of a tile they must be.</param>
        public Pair(float[] before, float[] after, CorrespondenceMap map, bool[] has, double least)
        {
            (_has, _least) = (has, least);
            _tile = Math.Max(LeastTile, map.Width / TilesAcross / 4 * 4);
            var (a, b) = (new Picture(before, map.Width, map.Height), new Picture(after, map.Width, map.Height));
            (_before, _after) = (a.Smoothed(), b.Smoothed());
            // A quarter of the size where a tile has pixels enough left for it, else half.
            (_smallBefore, _smallAfter, _scale) = (a.Halved(), b.Halved(), 2);
            if (_tile >= 40)
                (_smallBefore, _smallAfter, _scale) = (_smallBefore.Halved(), _smallAfter.Halved(), 4);
        }

        /// <summary>How many tiles lie in a row.</summary>
        public int Across => _before.Width / _tile;

        public Tile[] Read()
        {
            int across = Across, down = _before.Height / _tile;
            var tiles = new Tile[across * down];
            Parallel.For(0, tiles.Length, Compute.Options, () => new double[_tile * _tile], (t, _, seen) =>
            {
                tiles[t] = Read(t % across * _tile, t / across * _tile, seen);
                return seen;
            }, _ => { });
            return tiles;
        }

        private Tile Read(int left, int top, double[] seen)
        {
            if (left < Rim || top < Rim || left + _tile > _before.Width - Rim || top + _tile > _before.Height - Rim || !Holds(left, top, out var mean))
                return default;
            var (dx, dy) = Nearest(left, top);
            return Refined(left, top, mean, dx * _scale, dy * _scale, seen);
        }

        /// <summary>Whether enough of the tile has something to say and it has marks both ways to be known by.</summary>
        private bool Holds(int left, int top, out double mean)
        {
            var (levels, w) = (_before.Levels, _before.Width);
            var having = 0;
            mean = 0;
            for (var y = top; y < top + _tile; y++)
            {
                for (var x = left; x < left + _tile; x++)
                {
                    having += _has[y * w + x] ? 1 : 0;
                    mean += levels[y * w + x];
                }
            }
            var pixels = _tile * _tile;
            mean /= pixels;
            if (having < _least * pixels)
                return false;
            double spread = 0, xx = 0, xy = 0, yy = 0;
            for (var y = top; y < top + _tile; y++)
            {
                for (var x = left; x < left + _tile; x++)
                {
                    var k = y * w + x;
                    var level = levels[k] - mean;
                    double gx = levels[k + 1] - levels[k - 1], gy = levels[k + w] - levels[k - w];
                    spread += level * level;
                    xx += gx * gx;
                    xy += gx * gy;
                    yy += gy * gy;
                }
            }
            var half = (xx + yy) / 2;
            var weaker = half - Math.Sqrt((xx - yy) * (xx - yy) / 4 + xy * xy);
            return Math.Sqrt(spread / pixels) >= LeastSpread && weaker >= LeastBothWays * half;
        }

        /// <summary>Where the tile stands in the small picture after: of the places as like it as the likest, the nearest.</summary>
        private (int X, int Y) Nearest(int left, int top)
        {
            const int Side = 2 * Search + 1;
            int x0 = left / _scale, y0 = top / _scale, size = _tile / _scale;
            Span<double> likes = stackalloc double[Side * Side];
            likes.Fill(-2);
            var best = -1.0;
            int bx = 0, by = 0;
            for (var dy = -Search; dy <= Search; dy++)
            {
                for (var dx = -Search; dx <= Search; dx++)
                {
                    if (x0 + dx < 0 || y0 + dy < 0 || x0 + dx + size > _smallAfter.Width || y0 + dy + size > _smallAfter.Height)
                        continue;
                    var like = likes[(dy + Search) * Side + dx + Search] = Likeness(x0, y0, size, dx, dy);
                    if (like > best)
                        (best, bx, by) = (like, dx, dy);
                }
            }
            var far = bx * bx + by * by;
            for (var dy = -Search; dy <= Search; dy++)
            {
                for (var dx = -Search; dx <= Search; dx++)
                {
                    var like = likes[(dy + Search) * Side + dx + Search];
                    if (like < best - AsLike || dx * dx + dy * dy >= far)
                        continue;
                    // A place on the way up to a better one beside it is no place of its own.
                    var peak = true;
                    for (var j = Math.Max(-Search, dy - 1); peak && j <= Math.Min(Search, dy + 1); j++)
                        for (var i = Math.Max(-Search, dx - 1); peak && i <= Math.Min(Search, dx + 1); i++)
                            peak = likes[(j + Search) * Side + i + Search] <= like;
                    if (peak)
                        (bx, by, far) = (dx, dy, dx * dx + dy * dy);
                }
            }
            return (bx, by);
        }

        /// <summary>The correlation of the tile with what stands so far from it after, each with its own mean and contrast taken out.</summary>
        private double Likeness(int left, int top, int size, int dx, int dy)
        {
            var (a, b, w) = (_smallBefore.Levels, _smallAfter.Levels, _smallBefore.Width);
            double sa = 0, sb = 0, aa = 0, bb = 0, ab = 0;
            for (var y = top; y < top + size; y++)
            {
                for (var x = left; x < left + size; x++)
                {
                    double p = a[y * w + x], q = b[(y + dy) * w + x + dx];
                    sa += p;
                    sb += q;
                    aa += p * p;
                    bb += q * q;
                    ab += p * q;
                }
            }
            var n = size * size;
            double va = aa - sa * sa / n, vb = bb - sb * sb / n;
            return va > 0 && vb > 0 ? (ab - sa * sb / n) / Math.Sqrt(va * vb) : 0;
        }

        /// <summary>The shift to a hundredth of a pixel, by least squares with the tile's own gain and offset. A tile that leaves the picture on
        /// the way was asked and not found.</summary>
        private Tile Refined(int left, int top, double mean, double dx, double dy, double[] seen)
        {
            var (a, b, w, h) = (_before.Levels, _after.Levels, _before.Width, _before.Height);
            var n = _tile * _tile;
            var likeness = 0.0;
            for (var step = 0; step < MostSteps; step++)
            {
                double x0 = left + dx, y0 = top + dy;
                if (!(x0 >= 1 && y0 >= 1 && x0 + _tile < w - 1 && y0 + _tile < h - 1))
                    return new Tile(true, false, 0, 0);
                int i0 = (int)x0, j0 = (int)y0;
                double f = x0 - i0, g = y0 - j0, middle = 0;
                for (var i = 0; i < n; i++)
                {
                    var k = (j0 + i / _tile) * w + i0 + i % _tile;
                    seen[i] = (b[k] * (1 - f) + b[k + 1] * f) * (1 - g) + (b[k + w] * (1 - f) + b[k + w + 1] * f) * g;
                    middle += seen[i];
                }
                middle /= n;
                double aa = 0, bb = 0, ab = 0;
                for (var i = 0; i < n; i++)
                {
                    double p = a[(top + i / _tile) * w + left + i % _tile] - mean, q = seen[i] - middle;
                    aa += p * p;
                    bb += q * q;
                    ab += p * q;
                }
                likeness = ab / Math.Sqrt(Math.Max(aa * bb, 1e-9));
                var gain = ab / Math.Max(aa, 1e-9);
                if (!(gain > 0.1))
                    break;
                double xx = 0, xy = 0, yy = 0, rx = 0, ry = 0, mx = 0, my = 0;
                for (var i = 0; i < n; i++)
                {
                    var k = (top + i / _tile) * w + left + i % _tile;
                    double gx = (a[k + 1] - a[k - 1]) / 2 * gain, gy = (a[k + w] - a[k - w]) / 2 * gain, off = seen[i] - middle - gain * (a[k] - mean);
                    xx += gx * gx;
                    xy += gx * gy;
                    yy += gy * gy;
                    rx += gx * off;
                    ry += gy * off;
                    mx += gx;
                    my += gy;
                }
                xx -= mx * mx / n;
                yy -= my * my / n;
                xy -= mx * my / n;
                var det = xx * yy - xy * xy;
                if (!(det > 1e-9))
                    break;
                double ex = -(yy * rx - xy * ry) / det, ey = -(xx * ry - xy * rx) / det;
                var length = Math.Sqrt(ex * ex + ey * ey);
                var by = length > LongestStep ? LongestStep / length : 1;
                dx += ex * by;
                dy += ey * by;
                if (length < SmallestStep)
                    break;
            }
            return new Tile(true, likeness >= LeastLikeness && double.IsFinite(dx) && double.IsFinite(dy), dx, dy);
        }
    }
}
