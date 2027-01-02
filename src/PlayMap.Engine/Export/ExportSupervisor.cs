using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using PlayMap.Engine.Optimise;

namespace PlayMap.Engine.Export;

/// <summary>One export's worker process on the engine's side: its lines read, its errors logged, its pace told, and killed when the export
/// ends early. <see cref="Gone"/> says when the files it held are free.</summary>
internal sealed class ExportSupervisor
{
    private readonly Process _process;
    private readonly ExportOptions _options;
    private readonly ILogger _log;
    private readonly Lock _gate = new();
    private readonly TaskCompletionSource _killed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private ExportSupervisor(Process process, ExportOptions options, Action<WorkerEvent> said, ILogger log)
    {
        _process = process;
        _options = options;
        _log = log;
        Pid = process.Id;
        Gone = LifeAsync(said);
    }

    public int Pid { get; }

    /// <summary>Its exit code once it has gone, every line it said handed over before; null when it was killed and had not gone
    /// <see cref="ExportOptions.KillWait"/> later (a thread held in a driver): the node goes on without it.</summary>
    public Task<int?> Gone { get; }

    /// <param name="request">The job's file.</param>
    /// <param name="said">Hears each of the worker's lines, on its output's own thread.</param>
    public static ExportSupervisor Start(ExportOptions options, string request, Action<WorkerEvent> said, ILogger log)
    {
        var info = new ProcessStartInfo(options.Worker.FileName)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        // SVT-AV1 writes its settings to the error output of every process; its errors are left.
        info.Environment["SVT_LOG"] = "1";
        foreach (var word in (string[])[.. options.Worker.Prefix, ExportJob.Word, request])
            info.ArgumentList.Add(word);
        var process = new Process { StartInfo = info };
        try
        {
            process.Start();
            return new ExportSupervisor(process, options, said, log);
        }
        catch
        {
            process.Dispose();
            throw;
        }
    }

    /// <summary>Holds the worker between two frames, or lets it go on.</summary>
    public void Hold(bool on)
    {
        lock (_gate)
        {
            try
            {
                _process.StandardInput.WriteLine(WorkerProtocol.Knobs(new WorkerKnobs(on ? "waiting" : "run", 1, 1, false)));
                _process.StandardInput.Flush();
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
            {
                _log.LogDebug(ex, "The export worker's input is closed: it has ended.");
            }
        }
    }

    public void Kill()
    {
        try
        {
            _options.Kill(_process);
        }
        catch (InvalidOperationException ex)
        {
            _log.LogDebug(ex, "The export worker had ended already.");
        }
        catch (Exception ex) when (ex is Win32Exception or AggregateException)
        {
            _log.LogWarning(ex, "The export worker could not be killed.");
        }
        _killed.TrySetResult();
    }

    private async Task<int?> LifeAsync(Action<WorkerEvent> said)
    {
        var errors = DrainAsync();
        var lines = ReadAsync(said);
        await Task.WhenAny(lines, _killed.Task);
        // One that closed its output and stays is killed as well: a job's worker does nothing after its last line.
        if (!Left() && !_killed.Task.IsCompleted)
        {
            Kill();
            Left();
        }
        if (!_process.HasExited)
        {
            _log.LogWarning("The export worker (pid {Pid}) has not ended {Wait} after it was killed; the node goes on without it.", Pid, _options.KillWait);
            return null;
        }
        await Task.WhenAll(lines, errors);
        lock (_gate)
        {
            var code = _process.ExitCode;
            _process.Dispose();
            return code;
        }
    }

    /// <summary>Whether it has gone, its files closed: on Windows a killed process reads as exited while it still holds them.</summary>
    private bool Left() => _process.WaitForExit(_options.KillWait);

    private async Task ReadAsync(Action<WorkerEvent> said)
    {
        try
        {
            await WorkerPipe.ReadAsync(_process.StandardOutput, "export output", line =>
            {
                if (WorkerProtocol.Parse(line) is { } e)
                    said(e);
            });
        }
        catch (IOException ex)
        {
            _log.LogDebug(ex, "The export worker's output closed.");
        }
    }

    private async Task DrainAsync()
    {
        try
        {
            await WorkerPipe.ReadAsync(_process.StandardError, "export errors", line => _log.LogWarning("export worker: {Line}", line));
        }
        catch (IOException ex)
        {
            _log.LogDebug(ex, "The export worker's error output closed.");
        }
    }
}
