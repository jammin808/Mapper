using System.Globalization;
using PlayMap.Core.Machine;
using PlayMap.Core.Time;

namespace PlayMap.PriorityProbe;

/// <summary>The burner: a process that saturates processors the way the product's own work can under its default claims. It claims
/// its class through the product's platform (Windows only: <see cref="WindowsPlatform.Claim"/>, the rest of the settings their
/// defaults) and reads back the class the OS then reports, starts its busy threads at the thread priority a new thread has (as the
/// Compute pool's threads do), writes its ready file once every thread runs, and stops itself at the instant it was given, on the
/// machine's monotonic clock: its control thread waits at the highest thread priority, so its stop is on time and it uses no
/// processor while it waits. On the way it stamps its process's processor time at the victim's window's start and end, each with the
/// instant it read it (a burner ready after the window's start stamps at once, and its stamp says so). Its row, written after the stop,
/// carries the processor time it used from ready to stop and those two stamps. On Windows a thread's processor time is counted in clock
/// ticks, so the process's total moves by whole ticks per thread. Told --pin core1 (the whole-core-free legs), each busy thread pins itself
/// to one logical processor of the plan <see cref="Os.WholeCoreFree"/> makes (every core but the last the OS lists) before it counts
/// itself started; told --pin n1 (the pinned one-free leg), to one of the logical processors less one, the last left free
/// (<see cref="Os.LessOnePinned"/>); the row says which logical processors were pinned and which left free; off Windows nothing is
/// pinned and the row says so, never as pinned. Told --window instead of the three instants (a node leg's burner, started while the
/// processors are still free, before the node goes to work), it claims its class, starts and pins its threads, parks them and says so
/// (burner.armed); it burns nothing until its control thread reads the window's three instants from that file, then lets every thread go
/// at once: a process that is already up has only to be woken beside a busy node, not started there.</summary>
internal static class Burner
{
    /// <summary>How long a parked burner waits for its window's file: past a node leg's own bounds up to the victim's ready file.</summary>
    public static readonly TimeSpan WindowBound = TimeSpan.FromMinutes(8);

    private static int _stop;

    /// <summary>burner --dir D --threads N --class high|normal --from MONO_NS --to MONO_NS --until MONO_NS [--pin none|core1|n1]: exit 0, or 3
    /// when the class it was told is not the class Windows reads back (its row is written either way). --from and --to are the victim's
    /// window. --window FILE in place of the three instants: parked until the file holds them as from,to,until (exit 4 with no row when
    /// it does not within <see cref="WindowBound"/>).</summary>
    public static int Run(Args args)
    {
        var dir = args.Text("dir");
        var threads = (int)Math.Min(args.Integer("threads"), 1024);
        var cls = args.Word("class", "high", "normal");
        var windowFile = args.Has("window") ? args.Text("window") : null;
        var (from, to, until) = windowFile is null ? (args.Integer("from"), args.Integer("to"), args.Integer("until")) : (0L, 0L, 0L);
        if (from > to || to > until)
            throw new ArgumentException("--from, --to and --until are instants in that order");
        var pin = args.Has("pin") ? args.Word("pin", "none", "core1", "n1") : "none";
        var plan = pin switch { "core1" => Os.WholeCoreFree(), "n1" => Os.LessOnePinned(), _ => null };
        Directory.CreateDirectory(dir);
        Thread.CurrentThread.Priority = ThreadPriority.Highest;

        var (startClass, startBase) = Os.ReadClass();
        string claimWords;
        string claimRead = "";
        string claimApplied = "";
        using var platform = Os.Platform();
        if (OperatingSystem.IsWindows())
        {
            var (priority, words) = WindowsPlatform.Claim(platform, cls);
            claimWords = words;
            claimRead = priority?.ReadBack ?? "";
            claimApplied = priority is { Applied: true } ? "yes" : "no";
        }
        else
        {
            claimWords = "the class claim is Windows only (WindowsMachinePlatform.ClaimProcess): nothing is claimed on " +
                System.Runtime.InteropServices.RuntimeInformation.OSDescription + "; the threads run at the class the process was started at";
        }
        var (readClass, readBase) = Os.ReadClass();
        var expected = cls == "high" ? "High" : "Normal";
        var told = OperatingSystem.IsWindows();
        var classOk = !told || (readClass == expected && claimApplied == "yes");

        var started = 0;
        var burning = 0;
        using var go = new ManualResetEventSlim(windowFile is null);
        var pinWords = new string[threads];
        var pinTo = new int[threads];
        for (var i = 0; i < threads; i++)
            pinTo[i] = plan is { Made: true } p && p.Pinned.Count > 0 ? p.Pinned[i % p.Pinned.Count] : -1;
        var workers = new Thread[threads];
        for (var i = 0; i < threads; i++)
        {
            var at = i;
            workers[i] = new Thread(() =>
            {
                // Pinned before it counts itself started, so the ready file is written only once every thread is where the plan put it.
                pinWords[at] = pinTo[at] >= 0 ? Os.PinCurrentThread(pinTo[at]) : "";
                Interlocked.Increment(ref started);
                go.Wait();
                Interlocked.Increment(ref burning);
                while (Volatile.Read(ref _stop) == 0)
                    Work.Run(20_000);
            })
            { IsBackground = true, Name = "burner " + (i + 1).ToString(CultureInfo.InvariantCulture) };
            workers[i].Start();
        }
        var spin = new SpinWait();
        while (Volatile.Read(ref started) < threads)
            spin.SpinOnce(sleep1Threshold: -1);
        if (windowFile is not null)
        {
            Files.WriteAllLines(Path.Combine(dir, "burner.armed"),
                [string.Create(CultureInfo.InvariantCulture, $"{MonoClock.Instance.NowNs},parked,{Environment.ProcessId}")]);
            if (WaitForWindow(windowFile) is not { } window)
            {
                Program.Say($"the burner was given no window within {WindowBound.TotalMinutes.ToString("0", CultureInfo.InvariantCulture)} min");
                Volatile.Write(ref _stop, 1);
                go.Set();
                foreach (var w in workers)
                    w.Join();
                return 4;
            }
            (from, to, until) = window;
            go.Set();
        }
        spin.Reset();
        while (Volatile.Read(ref burning) < threads)
            spin.SpinOnce(sleep1Threshold: -1);

        var readyNs = MonoClock.Instance.NowNs;
        var readyUtc = DateTime.UtcNow;
        var cpu0 = Os.ProcessCpuMs();
        Files.WriteAllLines(Path.Combine(dir, "burner.ready"),
            [string.Create(CultureInfo.InvariantCulture, $"{readyNs},{(classOk ? "ok" : "class not read back as told")},{Environment.ProcessId}")]);

        double cpuAtStart;
        long stampStart;
        double cpuAtEnd;
        long stampEnd;
        using (var timer = new RuntimeDeadlineTimer())
        {
            timer.WaitUntil(from);
            stampStart = MonoClock.Instance.NowNs;
            cpuAtStart = Os.ProcessCpuMs();
            timer.WaitUntil(to);
            stampEnd = MonoClock.Instance.NowNs;
            cpuAtEnd = Os.ProcessCpuMs();
            timer.WaitUntil(until);
        }
        var cpu1 = Os.ProcessCpuMs();
        var stopNs = MonoClock.Instance.NowNs;
        Volatile.Write(ref _stop, 1);
        foreach (var w in workers)
            w.Join();

        var (pinOutcome, pinnedCell, freeCell, pinCell) = PinRow(pin, plan, pinTo, pinWords);
        var wallMs = (stopNs - readyNs) / 1e6;
        Files.WriteCsv(Path.Combine(dir, "burner.csv"), Rows.BurnerHeader,
        [[
            Environment.OSVersion.Platform.ToString(), Environment.ProcessId.ToString(CultureInfo.InvariantCulture),
            Environment.ProcessorCount.ToString(CultureInfo.InvariantCulture), threads.ToString(CultureInfo.InvariantCulture), cls,
            startClass, startBase, claimApplied, claimRead, readClass, readBase, told ? (classOk ? "yes" : "no") : "not told", claimWords,
            readyNs.ToString(CultureInfo.InvariantCulture), readyUtc.ToString("o", CultureInfo.InvariantCulture),
            stopNs.ToString(CultureInfo.InvariantCulture), wallMs.ToString("0.0", CultureInfo.InvariantCulture),
            (cpu1 - cpu0).ToString("0.0", CultureInfo.InvariantCulture),
            wallMs > 0 ? ((cpu1 - cpu0) / wallMs).ToString("0.00", CultureInfo.InvariantCulture) : "",
            cpuAtStart.ToString("0.0", CultureInfo.InvariantCulture), stampStart.ToString(CultureInfo.InvariantCulture),
            cpuAtEnd.ToString("0.0", CultureInfo.InvariantCulture), stampEnd.ToString(CultureInfo.InvariantCulture),
            pinOutcome, pinnedCell, freeCell, pinCell,
        ]]);
        return classOk ? 0 : 3;
    }

    /// <summary>The window's three instants (from, to, until) once the file holds them whole and in order, looked for every 5 ms; null when
    /// it does not within <see cref="WindowBound"/>.</summary>
    private static (long From, long To, long Until)? WaitForWindow(string path)
    {
        using var timer = new RuntimeDeadlineTimer();
        var end = MonoClock.Instance.NowNs + (long)WindowBound.TotalMilliseconds * 1_000_000L;
        while (MonoClock.Instance.NowNs < end)
        {
            if (File.Exists(path))
            {
                try
                {
                    var cells = (File.ReadAllLines(path).FirstOrDefault() ?? "").Split(',');
                    if (cells.Length == 4 && cells[3] == "whole" && long.TryParse(cells[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var from)
                        && long.TryParse(cells[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var to)
                        && long.TryParse(cells[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var until) && from <= to && to <= until)
                        return (from, to, until);
                }
                catch (IOException)
                {
                    // Read while its writer still holds it: read again at the next look.
                }
            }
            timer.WaitUntil(MonoClock.Instance.NowNs + 5_000_000L);
        }
        return null;
    }

    /// <summary>The row's pin cells: "none" (not asked), "pinned" (every thread pinned as the plan put it), or "not pinned" (off Windows, no
    /// plan, or a thread Windows refused), with the logical processors pinned to and left free (as the plan named them: only "pinned" says
    /// they were taken) and the words.</summary>
    private static (string Outcome, string Pinned, string Free, string Words) PinRow(string pin, CorePlan? plan, int[] pinTo, string[] pinWords)
    {
        if (pin == "none" || plan is null)
            return ("none", "", "", "");
        if (!plan.Made)
            return ("not pinned", "", "", plan.Words);
        var refused = pinWords.Where(w => w.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        var pinned = Os.Join(pinTo.Where(p => p >= 0).Distinct().OrderBy(p => p));
        return refused.Count == 0
            ? ("pinned", pinned, Os.Join(plan.Free), plan.Words)
            : ("not pinned", pinned, Os.Join(plan.Free), plan.Words + "; " + string.Join("; ", refused));
    }
}
