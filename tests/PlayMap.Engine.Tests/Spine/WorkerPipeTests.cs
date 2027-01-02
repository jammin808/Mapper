using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using PlayMap.Core.Effects;
using PlayMap.Engine.Export;
using PlayMap.Engine.Optimise;
using PlayMap.Engine.ShaderWorker;
using PlayMap.Engine.Tests.Optimise;
using Xunit.Abstractions;

namespace PlayMap.Engine.Tests.Spine;

/// <summary>What the engine's three kinds of worker cost its thread pool while they run: the pool threads their pipes hold, and the longest
/// an item queued to the pool waited to start while one worker says a line every quarter of a second and the others say nothing. Beside them
/// the same processes read by .NET's own <c>ReadLineAsync</c>. The workers are the system's own programs, so nothing but their pipes is
/// measured; the readings are in the test's output.</summary>
[Collection(WorkerPipesCollection.Name)]
public sealed class WorkerPipeTests(ITestOutputHelper output)
{
    private static readonly TimeSpan Measured = TimeSpan.FromSeconds(12);
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    /// <summary>A worker that says a line every quarter of a second, as an export and an optimise do, until it is killed.</summary>
    private static WorkerLaunch Talker() => OperatingSystem.IsWindows()
        // What the engine adds to the words lands after the comment's mark.
        ? new WorkerLaunch(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
            ["-NoProfile", "-NonInteractive", "-Command", "while (1) { [Console]::Out.WriteLine('drawn'); Start-Sleep -Milliseconds 250 } #"])
        : new WorkerLaunch("/bin/sh", ["-c", "while :; do echo drawn; sleep 0.25; done"]);

    [Fact]
    public async Task WhatTheWorkersPipesCostThePool()
    {
        var (held, waited) = await CostAsync("the engine's workers", EngineWorkersAsync);
        var (plainHeld, plainWaited) = await CostAsync("the same read with ReadLineAsync", PlainWorkersAsync);
        Assert.True(held >= 0 && plainHeld >= 0 && waited > TimeSpan.Zero && plainWaited > TimeSpan.Zero);
    }

    private async Task<(int Held, TimeSpan Waited)> CostAsync(string what, Func<Func<Task>, Task> workers)
    {
        // The threads an earlier test had the pool add leave it after twenty idle seconds.
        await OwnThread.StartAsync("pool at rest", () =>
        {
            var clock = Stopwatch.StartNew();
            while (ThreadPool.ThreadCount > Environment.ProcessorCount && clock.Elapsed < TimeSpan.FromSeconds(25))
                Thread.Sleep(100);
            return Task.CompletedTask;
        });
        var before = Busy();
        int held = 0, threads = 0;
        var waited = TimeSpan.Zero;
        await workers(() =>
        {
            return OwnThread.StartAsync("pool measure", () =>
            {
                Thread.Sleep(3000);
                held = Busy() - before;
                waited = LongestWait();
                threads = ThreadPool.ThreadCount;
                return Task.CompletedTask;
            });
        });
        output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"{what}: {held} pool threads held, the longest wait for one {waited.TotalMilliseconds:0} ms in {Measured.TotalSeconds:0} s, {threads} threads at its end ({before} busy before, {Environment.ProcessorCount} processors)"));
        return (held, waited);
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

    /// <summary>An export's worker that talks, an optimise worker and a shader worker that say nothing.</summary>
    private static async Task EngineWorkersAsync(Func<Task> measure)
    {
        var export = ExportSupervisor.Start(new ExportOptions { Worker = Talker() }, "none.json", _ => { }, NullLogger.Instance);
        var optimise = new OptimiseSupervisor(new OptimiseOptions { Worker = OptimiseWorkerEndTests.Sleeper(), StopGrace = TimeSpan.FromMilliseconds(100) }, NullLogger.Instance);
        await using var shaders = new ShaderWorkerHost(new ShaderWorkerOptions { Worker = OptimiseWorkerEndTests.Sleeper(), StartWait = TimeSpan.FromMinutes(5) },
            new ShaderQuarantine(), NullLogger.Instance);
        try
        {
            Assert.True(optimise.EnsureStarted());
            var compile = shaders.CompileAsync("Measured", "void main() { }", null, CancellationToken.None);
            await measure();
            Assert.True(optimise.Running && shaders.Facts.Running && !export.Gone.IsCompleted && !compile.IsCompleted);
        }
        finally
        {
            export.Kill();
            await export.Gone.WaitAsync(Patience);
            await optimise.DisposeAsync();
        }
    }

    /// <summary>The same three processes, each line of theirs awaited.</summary>
    private static async Task PlainWorkersAsync(Func<Task> measure)
    {
        var all = new[] { Talker(), OptimiseWorkerEndTests.Sleeper(), OptimiseWorkerEndTests.Sleeper() }.Select(Started).ToList();
        try
        {
            foreach (var p in all)
            {
                _ = ReadAsync(p.StandardOutput);
                _ = ReadAsync(p.StandardError);
            }
            await measure();
            Assert.All(all, p => Assert.False(p.HasExited));
        }
        finally
        {
            foreach (var p in all)
            {
                p.Kill(entireProcessTree: true);
                Assert.True(p.WaitForExit(Patience));
                p.Dispose();
            }
        }

        static async Task ReadAsync(StreamReader from)
        {
            try
            {
                string? line;
                do
                    line = await from.ReadLineAsync();
                while (line is not null);
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
            {
                // The process was let go while its last read was on the way.
            }
        }
    }

    private static Process Started(WorkerLaunch launch)
    {
        var info = new ProcessStartInfo(launch.FileName)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var word in launch.Prefix)
            info.ArgumentList.Add(word);
        return Process.Start(info) ?? throw new InvalidOperationException("the process did not start");
    }
}

/// <summary>The pool's threads are the whole process's: a measurement of them runs alone, after every parallel test.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class WorkerPipesCollection
{
    public const string Name = "Worker pipes";
}
