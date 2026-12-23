using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using PlayMap.Core.Content;
using PlayMap.Core.Time;
using PlayMap.Media;
using PlayMap.Media.Ffmpeg;

namespace PlayMap.FrameRead;

/// <summary>"PlayMap.FrameRead read …" says what each output in a recording of the frame code showed; "PlayMap.FrameRead make …" writes the
/// pattern as numbered pictures. A word it does not know is refused. It exits 0 for clean, 2 for faults found, 3 when not enough was read
/// to say, and 1 when it could not do what was asked.</summary>
public static class Program
{
    public const int CannotDo = 1;

    public const string Usage =
        """
        PlayMap.FrameRead read capture|camera <file or folder of stills> rate=<show's frame rate>
                          [refresh=<output's rate, when it is another>] [expect=<node>:<output>,...]
                          [turn=0|90|180|270] [stills=<pictures a second of a folder>] [--json]
        PlayMap.FrameRead make <W>x<H> <rate> <frames> <new folder>

        capture: a capture card on the output's signal.  camera: a camera looking at the light.
        Rates are written 25, 59.94 or 60000/1001.  A node is its id, its four-digit tag, or none.
        Exits 0 clean, 2 faults found, 3 not enough read to say, 1 could not do it.
        """;

    public static int Main(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        // A console tool answers on the console it was typed in.
#pragma warning disable RS0030
        return Run(args, Console.Out, Console.Error);
#pragma warning restore RS0030
    }

    /// <summary>Runs a command line: its answer on <paramref name="answer"/>, everything else on <paramref name="said"/>.</summary>
    public static int Run(IReadOnlyList<string> args, TextWriter answer, TextWriter said)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(answer);
        ArgumentNullException.ThrowIfNull(said);
        try
        {
            return (args.Count == 0 ? "" : args[0]) switch
            {
                "read" => Read([.. args.Skip(1)], answer, said),
                "make" => Make([.. args.Skip(1)], answer, said),
                "" => Refuse(said, "say read or make"),
                _ => Refuse(said, $"'{args[0]}' is not read or make"),
            };
        }
        catch (Exception ex) when (ex is MediaOpenException or FfmpegException or FfmpegUnavailableException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            said.WriteLine(ex.Message);
            return CannotDo;
        }
    }

    private static int Refuse(TextWriter said, string why)
    {
        said.WriteLine(why);
        said.WriteLine();
        said.WriteLine(Usage);
        return CannotDo;
    }

    private static int Read(IReadOnlyList<string> args, TextWriter answer, TextWriter said)
    {
        FrameCodeSource? source = null;
        string? path = null;
        FrameRate? rate = null, refresh = null, stills = null;
        ImmutableArray<FrameCodeExpected>? expected = null;
        int? turn = null;
        var json = false;
        foreach (var word in args)
        {
            if (source is null)
            {
                source = word switch { "capture" => FrameCodeSource.Capture, "camera" => FrameCodeSource.Camera, _ => null };
                if (source is null)
                    return Refuse(said, $"'{word}' is not capture or camera: a file cannot tell which it came from");
                continue;
            }
            if (path is null)
            {
                path = word;
                continue;
            }
            if (word == "--json" && !json)
            {
                json = true;
                continue;
            }
            var equals = word.IndexOf('=', StringComparison.Ordinal);
            var (name, value) = equals < 0 ? (word, "") : (word[..equals], word[(equals + 1)..]);
            switch (name)
            {
                case "rate" when rate is null && FrameRate.TryParse(value, out var r):
                    rate = r;
                    break;
                case "refresh" when refresh is null && FrameRate.TryParse(value, out var r):
                    refresh = r;
                    break;
                case "stills" when stills is null && FrameRate.TryParse(value, out var r):
                    stills = r;
                    break;
                case "turn" when turn is null && value is "0" or "90" or "180" or "270":
                    turn = int.Parse(value, CultureInfo.InvariantCulture);
                    break;
                case "expect" when expected is null:
                    if (!FrameCodeAsk.TryExpected(value, out var list, out var problem))
                        return Refuse(said, problem);
                    expected = list;
                    break;
                default:
                    return Refuse(said, path is not null && equals < 0 && (File.Exists(word) || Directory.Exists(word))
                        ? "one recording at a time: two files share no clock, so nothing can be said of one against the other"
                        : $"'{word}' is not understood here, or is said twice");
            }
        }
        if (source is null || path is null || rate is null)
            return Refuse(said, source is null ? "say capture or camera" : path is null ? "say which file or folder" : "say the show's frame rate: rate=60 or rate=60000/1001");
        if (string.IsNullOrWhiteSpace(path))
            return Refuse(said, "the file or folder has no name: say which");
        foreach (var given in new[] { rate, refresh, stills })
            if (given is { } r && FrameCodeAsk.Refusal(r) is { Length: > 0 } why)
                return Refuse(said, why);
        var ask = new FrameCodeAsk(source.Value, rate.Value) { Refresh = refresh, Expected = expected ?? [] };
        using var walk = FrameWalk.Open(path, stills ?? ask.OutputRate);
        said.WriteLine($"{path}: {walk.Words}");
        var report = FrameCodeReport.Of(ask, Told(walk.Codes(turn), said)).StoppedBy(walk.Stopped);
        answer.Write(json ? report.ToJson() + "\n" : report.Text());
        return report.ExitCode;
    }

    /// <summary>The same pictures, with a word every five seconds: a long recording is minutes of work.</summary>
    private static IEnumerable<FrameCodePicture> Told(IEnumerable<FrameCodePicture> pictures, TextWriter said)
    {
        var clock = Stopwatch.StartNew();
        var (count, next) = (0, 5);
        foreach (var picture in pictures)
        {
            yield return picture;
            count++;
            if (clock.Elapsed.TotalSeconds < next)
                continue;
            next += 5;
            said.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{count} pictures read, {picture.TimeNs / 1e9:0.0} s into it"));
        }
    }

    private static int Make(IReadOnlyList<string> args, TextWriter answer, TextWriter said)
    {
        if (args.Count != 4)
            return Refuse(said, "make takes a size, a rate, how many frames and a folder");
        var size = args[0].Split('x');
        if (size.Length != 2 || !int.TryParse(size[0], NumberStyles.None, CultureInfo.InvariantCulture, out var width)
            || !int.TryParse(size[1], NumberStyles.None, CultureInfo.InvariantCulture, out var height))
            return Refuse(said, $"'{args[0]}' is not a size: write 1920x1080");
        if (!FrameRate.TryParse(args[1], out var rate))
            return Refuse(said, $"'{args[1]}' is not a rate: write 25, 59.94 or 60000/1001");
        if (!int.TryParse(args[2], NumberStyles.None, CultureInfo.InvariantCulture, out var frames))
            return Refuse(said, $"'{args[2]}' is not a number of frames");
        if (string.IsNullOrWhiteSpace(args[3]))
            return Refuse(said, "the folder has no name: say which");
        if (FrameCodeSequence.Refusal(width, height, rate, frames) is { Length: > 0 } why)
            return Refuse(said, why);
        FrameCodeSequence.Write(args[3], width, height, rate, frames);
        answer.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"{frames} pictures of {width} x {height} at {rate} a second in {args[3]}, {FrameCodeSequence.FileName(0)} to {FrameCodeSequence.FileName(frames - 1)}"));
        return 0;
    }
}
