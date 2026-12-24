using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;

namespace PlayMap.Core.Content;

/// <summary>Why a frame code in a picture was not read.</summary>
public enum FrameCodeRefusal
{
    None,

    /// <summary>Nothing in the picture opens like a frame code.</summary>
    NoStrip,

    /// <summary>Fewer than <see cref="FrameCodeReader.MinModule"/> pixels a module.</summary>
    TooSmall,

    /// <summary>A pair's two cells too close to say which is the white one.</summary>
    TooFaint,

    /// <summary>One end of the strip is outside the picture, masked or covered.</summary>
    CutOff,

    /// <summary>The strip reads to its end and its check says a bit is wrong.</summary>
    CheckBitsWrong,

    /// <summary>Lines read, and fewer than <see cref="FrameCodeReader.AgreeingLines"/> neighbours say the same.</summary>
    LinesDisagree,

    /// <summary>Alternate lines say two different frames: two fields woven into one picture.</summary>
    Interlaced,

    /// <summary>The recording's own bytes are broken here, or in a picture this one is built on. The reader never says it: whoever took the
    /// picture out of the file does, and gives no reading of it, for a decoder patches such a picture out of its neighbours.</summary>
    Damaged,
}

/// <summary>One strip read: what it says, the picture rows its lines cross the picture's middle column at (a tear leaves two sightings
/// one above the other), how many lines said it, its left and right ends and module width in pixels, the slope of its lines, and
/// whether it reads right to left. A strip mirrored and one turned upside down look the same, so reversed says either.</summary>
public sealed record FrameCodeSighting(FrameCodeFields Fields, int FirstRow, int LastRow, int Lines, double Left, double Right, double Module, double Slope, bool Reversed);

/// <summary>A place where a strip was seen and not read, with the reason most of its lines gave.</summary>
public sealed record FrameCodeRefused(FrameCodeRefusal Reason, int FirstRow, int LastRow, int Lines, double Left, double Right);

/// <summary>What one picture says: its sightings by node, output and row, and the strips it holds that were refused. A refusal never
/// carries a number.</summary>
public sealed record FrameCodeReading(int Width, int Height, ImmutableArray<FrameCodeSighting> Sightings, ImmutableArray<FrameCodeRefused> Refusals)
{
    /// <summary>Why the picture says nothing: None when it says something, else the refusal most lines gave.</summary>
    public FrameCodeRefusal Reason => !Sightings.IsEmpty ? FrameCodeRefusal.None : Refusals.IsEmpty ? FrameCodeRefusal.NoStrip : Refusals.MaxBy(r => r.Lines)!.Reason;

    public static string Words(FrameCodeRefusal reason) => reason switch
    {
        FrameCodeRefusal.None => "",
        FrameCodeRefusal.TooSmall => "too small",
        FrameCodeRefusal.TooFaint => "too faint",
        FrameCodeRefusal.CutOff => "cut off",
        FrameCodeRefusal.CheckBitsWrong => "check bits wrong",
        FrameCodeRefusal.LinesDisagree => "lines disagree",
        FrameCodeRefusal.Interlaced => "interlaced: give a progressive capture",
        FrameCodeRefusal.Damaged => "the file is damaged here, or in a picture this one is built on",
        _ => "no strip",
    };
}

/// <summary>
/// Reads frame codes (<see cref="FrameCode"/>) out of one grey picture: a capture card's or a camera's, which finds the strips by itself
/// wherever they lie. Grey bytes in, sightings and refusals out; it holds no picture and no clock, and the same call reads the same.
///
/// <para><b>A line.</b> The four whites of the start guard are found against a local threshold (half way between the darkest and the
/// brightest within about twelve modules, at several module sizes), read either way; their length is the module. The pairs are then
/// walked cell against cell, the phase and the module width corrected at each pair's middle edge, which every pair has: a warp or a
/// perspective is followed, and a brightness ramp is not seen at all. A pair counts only when its cells differ by
/// <see cref="MinLevels"/> levels and by a fifth of the strongest of the last eight pairs; one that does not refuses its line, and so
/// does a wrong check. No bit is ever guessed.</para>
///
/// <para><b>A picture.</b> <see cref="AgreeingLines"/> neighbouring lines must say the same before it is a sighting. Level lines are
/// tried first; where they read nothing, or run out of a strip, lines sloped by up to twelve degrees either way. A picture turned by a
/// quarter or a half is said by the caller, never searched for.</para>
///
/// <para>One reader's buffers serve one thread.</para>
/// </summary>
public sealed class FrameCodeReader
{
    /// <summary>The least pixels a module is read at.</summary>
    public const double MinModule = 1.6;

    /// <summary>The least difference between a pair's two cells, in levels of 255.</summary>
    public const int MinLevels = 8;

    /// <summary>The least difference as a share of the strongest of the last eight pairs.</summary>
    public const double MinShare = 0.2;

    /// <summary>The neighbouring lines that must say the same.</summary>
    public const int AgreeingLines = 3;

    /// <summary>The widest and tallest picture read.</summary>
    public const int MaxSide = 16_384;

    /// <summary>Pairs that must follow a guard before what follows is called a strip at all.</summary>
    private const int StripPairs = 12;

    /// <summary>The rows two lines of one strip may lie apart: up to two unread between them.</summary>
    private const int NearRows = 3;

    /// <summary>The pairs that must show between the guards of a strip too small to be walked.</summary>
    private const int SmallPairs = 44;

    private const double PhaseGain = 0.4;
    private const double WidthGain = 0.12;

    /// <summary>How the width's own change is followed: a plane seen from the side narrows its modules all the way along.</summary>
    private const double ChangeGain = 0.004;

    /// <summary>What a cell leaves out at either side of itself: the blur carries its neighbour's light there.</summary>
    private const double CellEdge = 0.36;

    /// <summary>The module sizes the local threshold is taken for, an octave apart: a strip between two is found at either.</summary>
    private static readonly double[] Scales = [1.25, 2.5, 5, 10, 20, 40, 80];

    /// <summary>The slopes tried where level lines do not do: every two degrees up to twelve, either way.</summary>
    private static readonly double[] Slopes =
        [.. Enumerable.Range(1, 6).SelectMany(i => (double[])[-Math.Tan(2 * i * Math.PI / 180), Math.Tan(2 * i * Math.PI / 180)])];

    /// <summary>What one line found at one place.</summary>
    private readonly record struct Hit(int Row, FrameCodeRefusal Reason, FrameCodeFields Fields, double Left, double Right, double Module, bool Reversed)
    {
        public bool Read => Reason == FrameCodeRefusal.None;
    }

    private readonly record struct Tried(double At, double Module, bool Reversed);

    /// <summary>Lines at one place that belong together.</summary>
    private sealed class Run(Hit first)
    {
        public List<Hit> Hits { get; } = [first];
        public Hit Last => Hits[^1];
        public bool Closed { get; set; }
    }

    private float[] _line = [];
    private double[] _sum = [];
    private float[] _low = [];
    private float[] _high = [];
    private float[] _scratch = [];
    /// <summary>The line's edges by scale: found once, looked through for start guards and, where there are none, for stop guards.</summary>
    private readonly List<double>[] _found = [.. Scales.Select(_ => new List<double>())];
    private List<double> _edges = [];
    private readonly List<Tried> _tried = [];
    private readonly List<Hit> _hits = [];
    private int _n;

    /// <summary>Reads a picture: rows of <paramref name="stride"/> bytes (0: tightly packed), top row first. <paramref name="turn"/> is
    /// how many degrees clockwise the camera's picture is turned first (0, 90, 180 or 270): rows and columns answered are the turned
    /// picture's. <paramref name="like"/> is what a picture just before this one from the same place said: where this one says as much along
    /// the same slopes, no other is tried. A strip that has only now come in at another slope is then not found, so a recording is read
    /// without it every so many pictures.</summary>
    public FrameCodeReading Read(ReadOnlySpan<byte> grey, int width, int height, int stride = 0, int turn = 0, FrameCodeReading? like = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(width, MaxSide);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(height, MaxSide);
        if (stride == 0)
            stride = width;
        ArgumentOutOfRangeException.ThrowIfLessThan(stride, width);
        ArgumentOutOfRangeException.ThrowIfLessThan(grey.Length, (height - 1) * stride + width);
        if (turn != 0)
        {
            var turned = Turned(grey, width, height, stride, turn);
            var (across, down) = turn == 180 ? (width, height) : (height, width);
            return Upright(turned, across, down, across, like);
        }
        return Upright(grey, width, height, stride, like);
    }

    /// <summary>What one line of grey says by itself: the first code read on it, or the refusal of the strip on it. The three-line rule
    /// is the picture's, so a line alone is never a sighting.</summary>
    public (FrameCodeRefusal Reason, FrameCodeFields Fields) Line(ReadOnlySpan<byte> grey)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(grey.Length, MaxSide);
        _hits.Clear();
        Load(grey, grey.Length, 1, grey.Length, 0, 0);
        ReadLine(0, sloped: false);
        var read = _hits.FindIndex(h => h.Read);
        if (read >= 0)
            return (FrameCodeRefusal.None, _hits[read].Fields);
        return (_hits.Count > 0 ? _hits[0].Reason : FrameCodeRefusal.NoStrip, default);
    }

    private static byte[] Turned(ReadOnlySpan<byte> grey, int width, int height, int stride, int turn)
    {
        var to = new byte[width * height];
        for (var y = 0; y < height; y++)
        {
            var row = grey.Slice(y * stride, width);
            for (var x = 0; x < width; x++)
                to[turn switch
                {
                    90 => x * height + (height - 1 - y),
                    180 => (height - 1 - y) * width + (width - 1 - x),
                    270 => (width - 1 - x) * height + y,
                    _ => throw new ArgumentOutOfRangeException(nameof(turn), turn, "a picture is turned by 0, 90, 180 or 270 degrees"),
                }] = row[x];
        }
        return to;
    }

    // ---- the picture -----------------------------------------------------------------------------------------

    private FrameCodeReading Upright(ReadOnlySpan<byte> grey, int width, int height, int stride, FrameCodeReading? like)
    {
        _hits.Clear();
        for (var y = 0; y < height; y++)
        {
            Load(grey, width, height, stride, y, 0);
            ReadLine(y, sloped: false);
        }
        var (sightings, refusals) = Gather(0);
        // Where no level line went from end to end of a strip: every row. Else only the rows beside a strip the level lines ran out of, as a
        // keystone's outer bands have it, a second output's tilted strip beside a level one, and a tilt so small that a line or two still
        // spans the bar. A level strip that is only damaged leaves no such rows: a sloped line would mix its rows and no more.
        var from = 0;
        var to = height;
        if (_hits.Exists(h => h.Reason is FrameCodeRefusal.None or FrameCodeRefusal.CheckBitsWrong))
        {
            var sloping = refusals.FindAll(r => r.Reason is FrameCodeRefusal.CutOff or FrameCodeRefusal.TooFaint);
            if (sloping.Count == 0)
                return Answer(width, height, sightings, refusals);
            from = sloping.Min(r => r.FirstRow);
            to = sloping.Max(r => r.LastRow) + 1;
        }
        double[] known = like is null ? [] : [.. like.Sightings.Select(s => s.Slope).Where(s => s != 0).Distinct()];
        foreach (var slope in known)
            Along(grey, width, height, stride, slope, from, to, sightings);
        if (known.Length == 0 || sightings.Count < like!.Sightings.Length)
        {
            foreach (var slope in Slopes)
                if (!known.Contains(slope))
                    Along(grey, width, height, stride, slope, from, to, sightings);
        }
        // What a level line refused and a sloped one read was read.
        refusals.RemoveAll(r => sightings.Exists(s => s.Slope != 0 && s.Left < r.Right && r.Left < s.Right && Beside(s, r, width)));
        return Answer(width, height, sightings, refusals);
    }

    /// <summary>Reads along one slope and keeps what it says. Every third line first: a slope no line reads at is left at a third of its
    /// cost.</summary>
    private void Along(ReadOnlySpan<byte> grey, int width, int height, int stride, double slope, int from, int to, List<FrameCodeSighting> sightings)
    {
        var over = (int)Math.Ceiling(Math.Abs(slope) * width / 2);
        if (!Sloped(grey, width, height, stride, slope, from - over, to + over, NearRows))
            return;
        Sloped(grey, width, height, stride, slope, from - over, to + over, 1);
        foreach (var s in Gather(slope).Sightings)
            Keep(sightings, s);
    }

    /// <summary>Whether a refusal's rows touch a sloped sighting's own, at either end of it.</summary>
    private static bool Beside(FrameCodeSighting s, FrameCodeRefused r, int width)
    {
        var a = s.Slope * (s.Left - width / 2.0);
        var b = s.Slope * (s.Right - width / 2.0);
        return r.FirstRow <= s.LastRow + Math.Max(a, b) + NearRows && r.LastRow >= s.FirstRow + Math.Min(a, b) - NearRows;
    }

    /// <summary>Reads the lines of one slope whose middle lies on rows <paramref name="from"/> to <paramref name="to"/>; whether one read.</summary>
    private bool Sloped(ReadOnlySpan<byte> grey, int width, int height, int stride, double slope, int from, int to, int step)
    {
        _hits.Clear();
        for (var y = from; y < to; y += step)
        {
            Load(grey, width, height, stride, y, slope);
            ReadLine(y, sloped: true);
        }
        return _hits.Exists(h => h.Read);
    }

    /// <summary>A strip two neighbouring slopes read is one strip: the one with more lines stands.</summary>
    private static void Keep(List<FrameCodeSighting> sightings, FrameCodeSighting s)
    {
        for (var i = 0; i < sightings.Count; i++)
        {
            var o = sightings[i];
            if (o.Fields != s.Fields || o.Reversed != s.Reversed || o.FirstRow > s.LastRow || s.FirstRow > o.LastRow || o.Left > s.Right || s.Left > o.Right)
                continue;
            if (s.Lines > o.Lines)
                sightings[i] = s;
            return;
        }
        sightings.Add(s);
    }

    private static FrameCodeReading Answer(int width, int height, List<FrameCodeSighting> sightings, List<FrameCodeRefused> refusals) =>
        new(width, height,
            [.. sightings.OrderBy(s => s.Fields.Node).ThenBy(s => s.Fields.Output).ThenBy(s => s.FirstRow).ThenBy(s => s.Left)],
            [.. refusals.OrderBy(r => r.FirstRow).ThenBy(r => r.Left)]);

    /// <summary>The lines' hits as sightings (enough neighbours that say the same) and refusals (enough neighbours at one place that do
    /// not).</summary>
    private (List<FrameCodeSighting> Sightings, List<FrameCodeRefused> Refusals) Gather(double slope)
    {
        var runs = new List<Run>();
        foreach (var hit in _hits)
        {
            if (!hit.Read)
                continue;
            Run? same = null;
            foreach (var run in runs)
            {
                if (run.Closed || !SamePlace(run.Last, hit))
                    continue;
                if (hit.Row - run.Last.Row > NearRows)
                    run.Closed = true;
                else if (run.Last.Fields == hit.Fields)
                    same = run;
                else
                    // Another code at the same place ends a run: lines agree only with nothing else said between them.
                    run.Closed = true;
            }
            if (same is null)
                runs.Add(new Run(hit));
            else
                same.Hits.Add(hit);
        }
        var sightings = new List<FrameCodeSighting>();
        var left = new List<Hit>();
        foreach (var run in runs)
        {
            if (run.Hits.Count < AgreeingLines)
            {
                left.AddRange(run.Hits);
                continue;
            }
            var middle = run.Hits[run.Hits.Count / 2];
            sightings.Add(new FrameCodeSighting(middle.Fields, run.Hits[0].Row, run.Last.Row, run.Hits.Count, middle.Left, middle.Right, middle.Module, slope,
                middle.Reversed));
        }
        left.AddRange(_hits.Where(h => !h.Read));
        left.Sort((a, b) => a.Row.CompareTo(b.Row));
        return (sightings, Refused(left, sightings));
    }

    private static bool SamePlace(in Hit a, in Hit b) => a.Reversed == b.Reversed && Math.Abs(a.Left - b.Left) < 4 * Math.Max(a.Module, b.Module);

    private static List<FrameCodeRefused> Refused(List<Hit> left, List<FrameCodeSighting> sightings)
    {
        var places = new List<Run>();
        foreach (var hit in left)
        {
            var place = places.Find(p => hit.Row - p.Last.Row is > 0 and <= NearRows && SamePlace(p.Last, hit));
            if (place is null)
                places.Add(new Run(hit));
            else
                place.Hits.Add(hit);
        }
        var refusals = new List<FrameCodeRefused>();
        foreach (var place in places)
        {
            var hits = place.Hits;
            // The mixed rows at a band's edge or a tear belong to the strip beside them.
            if (hits.Count < AgreeingLines || sightings.Exists(s => s.Lines > hits.Count && s.FirstRow - NearRows <= hits[^1].Row && hits[0].Row <= s.LastRow + NearRows
                && s.Left < hits[0].Right && hits[0].Left < s.Right))
                continue;
            var reason = Interlaced(hits) ? FrameCodeRefusal.Interlaced
                : hits.GroupBy(h => h.Read ? FrameCodeRefusal.LinesDisagree : h.Reason).MaxBy(g => g.Count())!.Key;
            refusals.Add(new FrameCodeRefused(reason, hits[0].Row, hits[^1].Row, hits.Count, hits.Min(h => h.Left), hits.Max(h => h.Right)));
        }
        return refusals;
    }

    /// <summary>Whether lines say one code on the even rows and another on the odd.</summary>
    private static bool Interlaced(List<Hit> hits)
    {
        FrameCodeFields? even = null;
        FrameCodeFields? odd = null;
        var read = 0;
        foreach (var hit in hits)
        {
            if (!hit.Read)
                continue;
            read++;
            ref var field = ref (hit.Row & 1) == 0 ? ref even : ref odd;
            field ??= hit.Fields;
            if (field != hit.Fields)
                return false;
        }
        return read >= AgreeingLines && even is not null && odd is not null && even != odd;
    }

    // ---- a line ----------------------------------------------------------------------------------------------

    /// <summary>Takes one line of the picture: the pixels whose middle lies on row <paramref name="y"/> at the middle column, rows blended
    /// between where the line slopes, black outside the picture.</summary>
    private void Load(ReadOnlySpan<byte> grey, int width, int height, int stride, int y, double slope)
    {
        _n = width;
        if (_line.Length < width)
        {
            _line = new float[width];
            _sum = new double[width + 1];
            _low = new float[width];
            _high = new float[width];
            _scratch = new float[width];
        }
        if (slope == 0)
        {
            for (var x = 0; x < width; x++)
                _line[x] = grey[y * stride + x];
        }
        else
        {
            for (var x = 0; x < width; x++)
            {
                var at = y + slope * (x + 0.5 - width / 2.0);
                var row = (int)Math.Floor(at);
                var part = (float)(at - row);
                var above = row >= 0 && row < height ? grey[row * stride + x] : 0;
                var below = row + 1 >= 0 && row + 1 < height ? grey[(row + 1) * stride + x] : 0;
                _line[x] = above + (below - above) * part;
            }
        }
        var sum = 0.0;
        for (var x = 0; x < width; x++)
        {
            _sum[x] = sum;
            sum += _line[x];
        }
        _sum[width] = sum;
    }

    /// <summary>Reads the line taken. Of a sloped line only what it reads is wanted: its refusals are the level lines' to say.</summary>
    private void ReadLine(int row, bool sloped)
    {
        var line = _line.AsSpan(0, _n);
        var low = float.MaxValue;
        var high = float.MinValue;
        foreach (var v in line)
        {
            low = Math.Min(low, v);
            high = Math.Max(high, v);
        }
        if (high - low < LeastContrast)
            return;
        _tried.Clear();
        var first = _hits.Count;
        var scales = 0;
        // The smallest strip a scale finds must have room for the pairs that make it one.
        for (; scales < Scales.Length && Scales[scales] / 1.6 * (2 * StripPairs + 6) <= _n; scales++)
        {
            _edges = _found[scales];
            Edges(Scales[scales]);
            Guards(row, Scales[scales], reversed: false, stop: false);
            Guards(row, Scales[scales], reversed: true, stop: false);
        }
        // A strip whose start is gone still has its stop: said as cut off, never read.
        if (sloped || _hits.Count > first)
            return;
        _tried.Clear();
        for (var i = 0; i < scales; i++)
        {
            _edges = _found[i];
            Guards(row, Scales[i], reversed: false, stop: true);
            Guards(row, Scales[i], reversed: true, stop: true);
        }
    }

    /// <summary>The least difference a guard is looked for at: under <see cref="MinLevels"/>, so a strip too faint to read is said to be.</summary>
    private const float LeastContrast = 3;

    /// <summary>The line's edges against the local threshold: half way between the darkest and the brightest within twelve modules either
    /// side (in blocks of half a module), crossed by a twentieth of their difference before it counts, placed where the line crosses it.
    /// Edges alternate, the first one dark to light.</summary>
    private void Edges(double scale)
    {
        var block = Math.Max(1, (int)(scale / 2));
        var blocks = (_n + block - 1) / block;
        for (var b = 0; b < blocks; b++)
        {
            var low = float.MaxValue;
            var high = float.MinValue;
            var end = Math.Min(_n, (b + 1) * block);
            for (var x = b * block; x < end; x++)
            {
                low = Math.Min(low, _line[x]);
                high = Math.Max(high, _line[x]);
            }
            _low[b] = low;
            _high[b] = high;
        }
        var reach = (int)Math.Ceiling(12 * scale / block);
        Spread(_low, blocks, reach, darkest: true);
        Spread(_high, blocks, reach, darkest: false);

        _edges.Clear();
        var lit = false;
        for (var b = 0; b < blocks; b++)
        {
            var range = _high[b] - _low[b];
            var mid = (_low[b] + _high[b]) / 2;
            if (range < LeastContrast)
            {
                // Flat: dark, whatever its level.
                if (lit)
                    _edges.Add(b * block);
                lit = false;
                continue;
            }
            var up = mid + 0.05f * range;
            var down = mid - 0.05f * range;
            var end = Math.Min(_n, (b + 1) * block);
            for (var x = b * block; x < end; x++)
            {
                var v = _line[x];
                if (lit ? v >= down : v <= up)
                    continue;
                lit = !lit;
                _edges.Add(Crossing(x, mid, lit));
            }
        }
        if (lit)
            _edges.Add(_n);
    }

    /// <summary>Where the line crossed a level on its way to pixel <paramref name="x"/>, in pixels from the line's left edge.</summary>
    private double Crossing(int x, float level, bool rising)
    {
        var i = x;
        var floor = _edges.Count > 0 ? _edges[^1] : 0;
        while (i > 0 && i > floor && (rising ? _line[i - 1] > level : _line[i - 1] < level))
            i--;
        if (i == 0)
            return 0;
        var (a, b) = (_line[i - 1], _line[i]);
        var part = a == b ? 0.5 : Math.Clamp((level - a) / (double)(b - a), 0, 1);
        return Math.Max(floor, i - 0.5 + part);
    }

    /// <summary>Each block's extreme becomes the extreme of the blocks within <paramref name="reach"/> of it. Windows double in place, so
    /// the cost grows with the reach's logarithm; at the line's left edge the window keeps its width and lies further right.</summary>
    private void Spread(float[] v, int count, int reach, bool darkest)
    {
        var window = 2 * reach + 1;
        for (var covered = 1; covered < window;)
        {
            var step = Math.Min(covered, window - covered);
            var i = 0;
            // What lies ahead is read before anything writes it, so a vector at once answers what one at a time does.
            for (; i + step + Vector<float>.Count <= count; i += Vector<float>.Count)
            {
                var here = new Vector<float>(v, i);
                var ahead = new Vector<float>(v, i + step);
                (darkest ? Vector.Min(here, ahead) : Vector.Max(here, ahead)).CopyTo(v, i);
            }
            for (; i + step < count; i++)
                v[i] = darkest ? Math.Min(v[i], v[i + step]) : Math.Max(v[i], v[i + step]);
            covered += step;
        }
        Array.Copy(v, _scratch, count);
        for (var i = 0; i < count; i++)
            v[i] = _scratch[Math.Max(0, i - reach)];
    }

    /// <summary>Tries every white run of the line that could be the start guard's four whites (or, for a strip whose start is gone, the
    /// stop guard's two), read forward or from the right.</summary>
    private void Guards(int row, double scale, bool reversed, bool stop)
    {
        for (var k = 0; k + 1 < _edges.Count; k += 2)
        {
            var (from, to) = (_edges[k], _edges[k + 1]);
            var module = (to - from) / (stop ? 2 : 4);
            if (module < Math.Max(1, scale / 1.6) || module > scale * 1.6)
                continue;
            // The black either side, as long as the line's own edge where nothing follows.
            var left = from - (k > 0 ? _edges[k - 1] : 0);
            var right = (k + 2 < _edges.Count ? _edges[k + 2] : _n) - to;
            var (before, after) = reversed ? (right, left) : (left, right);
            var open = reversed ? k + 2 >= _edges.Count : k == 0;
            if ((!open && before < 2.4 * module) || after < (stop ? 2.3 : 1.3) * module || after > 5 * module)
                continue;
            var (start, end) = reversed ? (_n - to, _n - from) : (from, to);
            if (WasTried(start, module, reversed))
                continue;
            _tried.Add(new Tried(start, module, reversed));
            Walk(row, start, end, module, reversed, stop);
        }
    }

    /// <summary>Whether another scale found this guard already.</summary>
    private bool WasTried(double start, double module, bool reversed)
    {
        foreach (ref readonly var t in CollectionsMarshal.AsSpan(_tried))
            if (t.Reversed == reversed && Math.Abs(t.At - start) < 0.5 * module && Math.Abs(t.Module - module) < 0.15 * module)
                return true;
        return false;
    }

    /// <summary>The light between two places of the line, in the direction it is read.</summary>
    private double Light(double from, double to, bool reversed) => reversed ? Sum(_n - from) - Sum(_n - to) : Sum(to) - Sum(from);

    private double Sum(double x)
    {
        if (x <= 0)
            return 0;
        if (x >= _n)
            return _sum[_n];
        var i = (int)x;
        return _sum[i] + (x - i) * _line[i];
    }

    /// <summary>One cell's level: the mean over its middle.</summary>
    private double Cell(double from, double module, bool reversed) => Light(from + CellEdge * module, from + (1 - CellEdge) * module, reversed) / ((1 - 2 * CellEdge) * module);

    /// <summary>Walks a strip from the guard that ends at <paramref name="end"/>, and adds what it says, or why it was refused, to the
    /// line's hits. A guard with no <see cref="StripPairs"/> pairs behind it is no strip and adds nothing.</summary>
    private void Walk(int row, double start, double end, double module, bool reversed, bool stop)
    {
        var small = module < MinModule;
        var at = end + (stop ? 3 : 2) * module;
        var least = module * 0.35;
        var most = module * 3;
        Span<double> recent = stackalloc double[8];
        recent.Fill(Math.Abs(Cell(start + (stop ? 0.5 : 1.5) * module, module, reversed) - Cell(end + 0.5 * module, module, reversed)));
        var code = 0UL;
        var faint = false;
        var middle = 0.0;
        var change = 0.0;
        for (var i = 0; i < FrameCode.Pairs; i++)
        {
            if (at + 2 * module > _n + 0.25 * module)
            {
                Refuse(i, FrameCodeRefusal.CutOff);
                return;
            }
            var a = Cell(at, module, reversed);
            var b = Cell(at + module, module, reversed);
            var difference = Math.Abs(a - b);
            var strongest = Strongest(recent);
            if (difference < MinShare * strongest || strongest < LeastContrast)
            {
                Refuse(i, Dark(at, module, MinShare * strongest, reversed) ? FrameCodeRefusal.CutOff : FrameCodeRefusal.TooFaint);
                return;
            }
            faint |= difference < MinLevels;
            code = (code << 1) | (a > b ? 1UL : 0);
            middle = (a + b) / 2;
            recent[i & 7] = difference;
            // The pair's middle edge, by the share of the light between its cells' centres that is the first cell's.
            var first = (Light(at + 0.5 * module, at + 1.5 * module, reversed) - b * module) / (a - b);
            var off = Math.Clamp(first - 0.5 * module, -0.5 * module, 0.5 * module);
            at += PhaseGain * off;
            module += WidthGain * off + change;
            change += ChangeGain * off;
            at += 2 * module;
            if (module < least || module > most)
            {
                Refuse(i, FrameCodeRefusal.TooFaint);
                return;
            }
        }
        if (stop)
        {
            // Every pair and no start guard: covered or damaged at its start.
            Refuse(FrameCode.Pairs, FrameCodeRefusal.CutOff);
            return;
        }
        if (at + 5 * module > _n + 0.25 * module)
        {
            Refuse(FrameCode.Pairs, FrameCodeRefusal.CutOff);
            return;
        }
        var margin = MinShare / 2 * Strongest(recent);
        var stands = true;
        var ends = false;
        for (var k = 0; k < FrameCode.Stop.Length; k++)
        {
            var white = Cell(at + k * module, module, reversed) - middle;
            stands &= FrameCode.Stop[k] != 0 ? white > margin : white < -margin;
            ends |= FrameCode.Stop[k] != 0 && white > margin;
        }
        // The whole walk measures the module better than the guard's four did.
        small &= (at - end) / (2 + 2 * FrameCode.Pairs) < MinModule;
        at += 5 * module;
        if (small && stands)
            Add(FrameCodeRefusal.TooSmall, default);
        else if (faint)
            Refuse(FrameCode.Pairs, FrameCodeRefusal.TooFaint);
        else if (!stands)
            Refuse(FrameCode.Pairs, ends ? FrameCodeRefusal.CheckBitsWrong : FrameCodeRefusal.CutOff);
        else if (FrameCode.TryDecode(code, out var fields))
            Add(FrameCodeRefusal.None, fields);
        else
            Refuse(FrameCode.Pairs, FrameCodeRefusal.CheckBitsWrong);

        void Refuse(int pairs, FrameCodeRefusal reason)
        {
            // Steps this short are found in any blurred picture: a strip is called too small only from its start guard to its stop.
            if (small)
                Small();
            else if (pairs >= StripPairs)
                Add(reason, default);
        }

        void Small()
        {
            if (stop || SmallStrip(start, end, reversed) is not { } right)
                return;
            at = right;
            Add(FrameCodeRefusal.TooSmall, default);
        }

        void Add(FrameCodeRefusal reason, FrameCodeFields fields)
        {
            var to = Math.Min(at, _n);
            _hits.Add(new Hit(row, reason, fields, reversed ? _n - to : start, reversed ? _n - start : to, module, reversed));
        }
    }

    /// <summary>Where a strip under <see cref="MinModule"/> ends whose pairs the walk lost, null where there is none: at that size most
    /// pixels take in both sides of an edge, and the walk settles on the pixels' own beat. The stop guard's two whites are looked for as
    /// far from the start guard as they stand in a strip; what lies between must be pairs too.</summary>
    private double? SmallStrip(double start, double end, bool reversed)
    {
        const int apart = FrameCode.FirstPairModule - FrameCode.QuietModules + 2 * FrameCode.Pairs + 3;
        var guard = (end - start) / 4;
        var (nearest, furthest) = (start + 0.88 * apart * guard, start + 1.12 * apart * guard);
        var first = _edges.BinarySearch(reversed ? _n - furthest : nearest);
        for (var k = (first < 0 ? ~first : first) & ~1; k + 1 < _edges.Count; k += 2)
        {
            var (from, to) = reversed ? (_n - _edges[k + 1], _n - _edges[k]) : (_edges[k], _edges[k + 1]);
            if (reversed ? from < nearest : from > furthest)
                break;
            var module = (from - start) / apart;
            if (from < nearest || from > furthest || module >= MinModule || Math.Abs(to - from - 2 * module) > 0.6 * module)
                continue;
            // The black after it, as far as the line's own edge where nothing follows.
            var next = reversed ? _n - (k > 0 ? _edges[k - 1] : 0) : k + 2 < _edges.Count ? _edges[k + 2] : _n;
            if (next < _n && next - to < 2.3 * module)
                continue;
            if (PairsAt(start + (FrameCode.FirstPairModule - FrameCode.QuietModules) * module, module, reversed) >= SmallPairs)
                return to;
        }
        return null;
    }

    /// <summary>How many of a strip's pairs show one cell over and one under the light around them. Nine pairs of a strip are even light
    /// whatever they say; steps a blur left are wider than a cell, and both cells of most pairs lie on one side.</summary>
    private int PairsAt(double at, double module, bool reversed)
    {
        var pairs = 0;
        for (var i = 0; i < FrameCode.Pairs; i++, at += 2 * module)
        {
            var even = Light(at - 8 * module, at + 10 * module, reversed) / (18 * module);
            var a = Cell(at, module, reversed) - even;
            var b = Cell(at + module, module, reversed) - even;
            if (a > 0 != b > 0 && Math.Abs(a - b) >= LeastContrast)
                pairs++;
        }
        return pairs;
    }

    private static double Strongest(ReadOnlySpan<double> recent)
    {
        var most = 0.0;
        foreach (var d in recent)
            most = Math.Max(most, d);
        return most;
    }

    /// <summary>Whether nothing of a strip follows: the next six pairs all without a difference that counts.</summary>
    private bool Dark(double at, double module, double least, bool reversed)
    {
        for (var i = 0; i < 6; i++, at += 2 * module)
        {
            if (at + 2 * module > _n)
                break;
            if (Math.Abs(Cell(at, module, reversed) - Cell(at + module, module, reversed)) >= least)
                return false;
        }
        return true;
    }
}
