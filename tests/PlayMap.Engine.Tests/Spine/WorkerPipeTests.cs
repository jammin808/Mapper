using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PlayMap.Core.Effects;
using PlayMap.Engine.Export;
using PlayMap.Engine.Optimise;
using PlayMap.Engine.ShaderWorker;
using PlayMap.Engine.Tests.Host;
using PlayMap.Engine.Tests.Optimise;
using Xunit.Abstractions;

namespace PlayMap.Engine.Tests.Spine;

/// <summary>A worker's pipes are read off the thread pool: on Windows a read of a quiet worker holds the thread it runs on for as long as the
/// worker says nothing, and a pool short of threads leaves every socket and timer of the engine waiting. The workers here are the system's own
/// programs, so nothing but their pipes is looked at.</summary>
[Collection(WorkerPipesCollection.Name)]
public sealed class WorkerPipeTests(ITestOutputHelper output)
{
    private static readonly TimeSpan Measured = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);
    private const string Wrong = "something went wrong";

    /// <summary>A worker of the system's shell: what the engine adds to the words lands after the script.</summary>
    private static WorkerLaunch Shell(string windows, string elsewhere) => OperatingSystem.IsWindows()
        ? new WorkerLaunch(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
            ["-NoProfile", "-NonInteractive", "-Command", windows + " #"])
        : new WorkerLaunch("/bin/sh", ["-c", elsewhere]);

    /// <summary>A worker that says a line every quarter of a second, as an export and an optimise do, until it is killed.</summary>
    private static WorkerLaunch Talker() => Shell("while (1) { [Console]::Out.WriteLine('drawn'); Start-Sleep -Milliseconds 250 }",
        "while :; do echo drawn; sleep 0.25; done");

    private static OptimiseSupervisor Optimiser(WorkerLaunch worker, ILogger log) =>
        new(new OptimiseOptions { Worker = worker, StopGrace = TimeSpan.FromMilliseconds(100) }, log);

    private static ShaderWorkerHost Shaders(WorkerLaunch worker, ILogger log) =>
        new(new ShaderWorkerOptions { Worker = worker, StartWait = TimeSpan.FromMinutes(5) }, new ShaderQuarantine(), log);

    [Fact]
    public async Task EveryLineOfEveryWorkerIsHeardOffThePool()
    {
        var dir = Directory.CreateTempSubdirectory("playmap-pipes-");
        try
        {
            var file = Path.Combine(dir.FullName, "said.txt");
            await File.WriteAllTextAsync(file, WorkerProtocol.Progress("job", 1, 2, 3) + "\n");
            var worker = Shell($"Get-Content -LiteralPath '{file}'; [Console]::Error.WriteLine('{Wrong}'); Start-Sleep 3600",
                $"cat '{file}'; echo '{Wrong}' >&2; exec sleep 3600");
            using var heard = new Heard();
            var export = ExportSupervisor.Start(new ExportOptions { Worker = worker }, "none.json", _ => heard.Add("export said"), heard.For("export"));
            var optimise = Optimiser(worker, heard.For("optimise"));
            optimise.Event += _ => heard.Add("optimise said");
            await using var shaders = Shaders(worker, heard.For("shaders"));
            try
            {
                Assert.True(optimise.EnsureStarted());
                _ = shaders.CompileAsync("Measured", "void main() { }", null, CancellationToken.None);
                string[] all = ["export said", "export Warning", "optimise said", "optimise Warning", "shaders Debug", "shaders Warning"];
                Assert.True(await Eventually.TrueAsync(() => all.All(heard.Pool.ContainsKey), (int)Patience.TotalMilliseconds),
                    "heard only: " + string.Join(", ", heard.Pool.Keys));
                Assert.Equal([], all.Where(a => heard.Pool[a]));
            }
            finally
            {
                export.Kill();
                await export.Gone.WaitAsync(Patience);
                await optimise.DisposeAsync();
            }
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task APipesLinesComeInOrderAndItsEndAfterThem()
    {
        var lines = new List<string>();
        await WorkerPipe.ReadAsync(Pipe("one\ntwo\nthree"), "pipe", lines.Add).WaitAsync(Patience);
        Assert.Equal(["one", "two", "three"], lines);

        lines.Clear();
        var ex = await Assert.ThrowsAsync<IOException>(() => WorkerPipe.ReadAsync(Pipe("one\ntwo\nthree"), "pipe", line =>
        {
            lines.Add(line);
            if (line == "two")
                throw new IOException("the disk");
        }).WaitAsync(Patience));
        Assert.Equal("the disk", ex.Message);
        Assert.Equal(["one", "two"], lines);

        static StreamReader Pipe(string text) => new(new MemoryStream(Encoding.UTF8.GetBytes(text)));
    }

    /// <summary>An export's worker that says a line every quarter of a second, an optimise worker and a shader worker that say nothing.</summary>
    [Fact]
    public async Task TheWorkersKeepNoThreadOfThePool()
    {
        // Awaited, as the second count is: a test that blocked here would count its own thread in one of them only.
        var before = 0;
        await OwnThread.StartAsync("pool before", () =>
        {
            before = Busy();
            return Task.CompletedTask;
        });
        var export = ExportSupervisor.Start(new ExportOptions { Worker = Talker() }, "none.json", _ => { }, NullLogger.Instance);
        var optimise = Optimiser(OptimiseWorkerEndTests.Sleeper(), NullLogger.Instance);
        await using var shaders = Shaders(OptimiseWorkerEndTests.Sleeper(), NullLogger.Instance);
        try
        {
            Assert.True(optimise.EnsureStarted());
            var compile = shaders.CompileAsync("Measured", "void main() { }", null, CancellationToken.None);
            var (held, waited) = (0, TimeSpan.Zero);
            await OwnThread.StartAsync("pool beside the workers", () =>
            {
                Thread.Sleep(1000);
                held = Busy() - before;
                waited = LongestWait();
                return Task.CompletedTask;
            });
            output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{held} pool threads held, the longest wait for one {waited.TotalMilliseconds:0} ms in {Measured.TotalSeconds:0} s ({before} busy before, {Environment.ProcessorCount} processors)"));
            Assert.True(optimise.Running && shaders.Facts.Running && !export.Gone.IsCompleted && !compile.IsCompleted);
            Assert.True(held <= 0, $"{held} pool threads held");
        }
        finally
        {
            export.Kill();
            await export.Gone.WaitAsync(Patience);
            await optimise.DisposeAsync();
        }
    }

    /// <summary>The fewest pool threads at work over a second: a thread that is held is in every look.</summary>
    private static int Busy()
    {
        var least = int.MaxValue;
        for (var i = 0; i < 50; i++)
        {
            ThreadPool.GetMaxThreads(out var most, out _);
            ThreadPool.GetAvailableThreads(out var free, out _);
            least = Math.Min(least, most - free);
            Thread.Sleep(20);
        }
        return least;
    }

    /// <summary>The longest an item queued to the pool waited to start, one at a time; the last counts as far as it has waited.</summary>
    private static TimeSpan LongestWait()
    {
        var worst = TimeSpan.Zero;
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < Measured)
        {
            var asked = clock.Elapsed;
            var at = 0L;
            ThreadPool.UnsafeQueueUserWorkItem(_ => Volatile.Write(ref at, clock.Elapsed.Ticks), null);
            while (Volatile.Read(ref at) == 0 && clock.Elapsed < Measured)
                Thread.Sleep(1);
            var started = Volatile.Read(ref at);
            var waited = (started == 0 ? clock.Elapsed : TimeSpan.FromTicks(started)) - asked;
            if (waited > worst)
                worst = waited;
            Thread.Sleep(20);
        }
        return worst;
    }

    /// <summary>What was heard, and whether any of it was heard on a thread of the pool.</summary>
    private sealed class Heard : ILoggerProvider
    {
        public ConcurrentDictionary<string, bool> Pool { get; } = new(StringComparer.Ordinal);

        public void Add(string what)
        {
            var pool = Thread.CurrentThread.IsThreadPoolThread;
            Pool.AddOrUpdate(what, pool, (_, was) => was || pool);
        }

        public ILogger For(string who) => CreateLogger(who);

        public ILogger CreateLogger(string categoryName) => new Lines(this, categoryName);

        public void Dispose()
        {
            // Nothing is held.
        }

        private sealed class Lines(Heard heard, string who) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                // The lines of a worker alone: the engine's own words are logged where they are said.
                var words = formatter(state, exception);
                if (words.Contains(Wrong, StringComparison.Ordinal) || words.Contains("progress", StringComparison.Ordinal))
                    heard.Add($"{who} {logLevel}");
            }
        }
    }
}

/// <summary>The pool's threads are the whole process's: a measurement of them runs alone, after every parallel test.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class WorkerPipesCollection
{
    public const string Name = "Worker pipes";
}
