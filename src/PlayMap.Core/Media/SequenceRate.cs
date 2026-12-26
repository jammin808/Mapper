using System.Globalization;
using System.Numerics;
using PlayMap.Core.Model;
using PlayMap.Core.Time;

namespace PlayMap.Core.Media;

/// <summary>An image sequence's rate: pictures carry none, so it is what a person (or the list beside the pictures) says, and an item
/// without one holds an empty rate and plays at <see cref="Default"/>. What is typed is read here into an exact fraction or refused in
/// words, never rounded; and what an item says of its rate is made here from the item, wherever it is shown. Pure; any
/// thread.</summary>
public static class SequenceRate
{
    /// <summary>The slowest and the fastest a sequence is given, pictures a second.</summary>
    public const int Lowest = 1;
    public const int Highest = 240;

    /// <summary>What a sequence plays at until its rate is given.</summary>
    public static readonly FrameRate Default = FrameRate.Fps25;

    /// <summary>What an item says while its rate is not given.</summary>
    public const string NotGiven = "rate not given: plays at 25";

    /// <summary>A rate as the project keeps it: the fraction in lowest terms, always with its denominator ("50/1", "30000/1001").</summary>
    public static string Word(FrameRate rate) => string.Create(CultureInfo.InvariantCulture, $"{rate.Numerator}/{rate.Denominator}");

    /// <summary>Reads a typed rate: a fraction, a whole number, or a decimal within a hundredth of 23.976, 29.97, 59.94 or 119.88 (kept as
    /// n × 1000/1001). Any other decimal is refused with the fraction that would say it exactly.</summary>
    public static bool TryRead(string? text, out FrameRate rate, out string why)
    {
        rate = default;
        var word = (text ?? "").Trim();
        var shown = word.Length == 0 ? "an empty word" : SequenceFrames.Shown(word);
        var slash = word.IndexOf('/', StringComparison.Ordinal);
        BigInteger over, under;
        if (slash >= 0)
        {
            if (!Digits(word.AsSpan(0, slash), out over) || !Digits(word.AsSpan(slash + 1), out under) || over.IsZero || under.IsZero)
                return No($"{shown} is not a rate: write 50, 29.97 or 30000/1001", out why);
        }
        else
        {
            var point = word.IndexOf('.', StringComparison.Ordinal);
            var whole = point < 0 ? word.AsSpan() : word.AsSpan(0, point);
            var part = point < 0 ? default : word.AsSpan(point + 1);
            var fraction = BigInteger.Zero;
            if (!Digits(whole, out over) || (point >= 0 && !Digits(part, out fraction)))
                return No($"{shown} is not a rate: write 50, 29.97 or 30000/1001", out why);
            under = BigInteger.Pow(10, part.Length);
            over = over * under + fraction;
            foreach (var nominal in (ReadOnlySpan<int>)[24, 30, 60, 120])
            {
                // Within a hundredth of nominal × 1000/1001, as FrameRate.TryParse reads the same decimals.
                var apart = BigInteger.Abs(over * 1001 - under * nominal * 1000);
                if (over % under != 0 && apart * 100 < under * 1001)
                    (over, under) = (nominal * 1000, 1001);
            }
        }
        var common = BigInteger.GreatestCommonDivisor(over, under);
        if (!common.IsZero)
            (over, under) = (over / common, under / common);
        if (over < under * Lowest || over > under * Highest)
            return No(string.Create(CultureInfo.InvariantCulture, $"{shown} is outside {Lowest} to {Highest} pictures a second"), out why);
        if (slash < 0 && under != 1 && under != 1001)
            return No($"{shown} is not exact — write {Exact(over, under)}", out why);
        if (over > int.MaxValue || under > int.MaxValue)
            return No($"{shown} is a finer fraction than a rate is kept in", out why);
        rate = new FrameRate((int)over, (int)under);
        why = "";
        return true;
    }

    /// <summary>The rate an item plays at: its own, or <see cref="Default"/> when none is given.</summary>
    public static FrameRate Of(MediaInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        return FrameRate.TryParse(info.FrameRate, out var rate) && rate.IsValid ? rate : Default;
    }

    /// <summary>How many pictures a sequence has, from its rate and duration: the exact inverse of <see cref="At"/>.</summary>
    public static long Count(MediaInfo info) => Of(info).FrameAt(info.DurationNs);

    /// <summary>The same pictures at another rate: the rate, and the duration it gives them.</summary>
    public static MediaInfo At(MediaInfo info, FrameRate rate)
    {
        ArgumentNullException.ThrowIfNull(info);
        return info with { FrameRate = Word(rate), DurationNs = rate.TimeOf(Count(info)) };
    }

    /// <summary>Whether an item is an imported sequence nobody has said the rate of (one that was refused has no pictures to
    /// rate).</summary>
    public static bool Missing(MediaItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.Kind == MediaKind.ImageSequence && item.ContentHash.Length > 0 && item.Info.FrameRate.Length == 0;
    }

    /// <summary>A sequence in a line: "120 pictures · 50/1", or that its rate is not given.</summary>
    public static string Words(MediaItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return Pictures(Count(item.Info)) + " · " + (Missing(item) ? NotGiven : item.Info.FrameRate);
    }

    /// <summary>"1 picture", "120 pictures".</summary>
    public static string Pictures(long count) => string.Create(CultureInfo.InvariantCulture, $"{count} picture{(count == 1 ? "" : "s")}");

    // The decimal is a rounded n × 1000/1001 when one is within a hundredth of it; else its own digits as a fraction.
    private static string Exact(BigInteger over, BigInteger under)
    {
        var nominal = (over * 1001 + under * 500) / (under * 1000);
        var apart = BigInteger.Abs(over * 1001 - under * nominal * 1000);
        var (n, d) = nominal > 0 && apart * 100 < under * 1001 ? (nominal * 1000, new BigInteger(1001)) : (over, under);
        return n.ToString(CultureInfo.InvariantCulture) + "/" + d.ToString(CultureInfo.InvariantCulture);
    }

    // Plain ASCII digits, few enough that the sums above stay small.
    private static bool Digits(ReadOnlySpan<char> text, out BigInteger value)
    {
        value = BigInteger.Zero;
        if (text.Length is 0 or > 18 || text.IndexOfAnyExceptInRange('0', '9') >= 0)
            return false;
        value = long.Parse(text, NumberStyles.None, CultureInfo.InvariantCulture);
        return true;
    }

    private static bool No(string words, out string why)
    {
        why = words;
        return false;
    }
}
