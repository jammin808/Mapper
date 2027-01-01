using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace PlayMap.Tests;

/// <summary>A share of one file that can stop answering, as one does whose machine has gone: while it is held every ask for the file, or for a place
/// in it, waits until it is let go. What was sent before is the player's. Or it breaks: what lies from a byte on is not sent, and the line is closed.
/// </summary>
internal sealed class HeldShare : IAsyncDisposable
{
    /// <summary>What is sent at once, with a pause after it. A player reads on to a place no further than the system's buffer for the line instead of
    /// asking for it, and the system makes that buffer larger for what comes at full speed: in pieces it stays far smaller than the way to any place a
    /// test goes to, which is then asked for.</summary>
    private const int PieceBytes = 32_768;

    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly TaskCompletionSource _asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _letGo = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly string _name;
    private readonly byte[] _file;
    private readonly Task _serving;
    private volatile bool _held;
    private volatile int _breaksAt = int.MaxValue;

    public HeldShare(string name, byte[] file, bool held = false)
    {
        (_name, _file, _held) = (name, file, held);
        // What a player has not read holds the server's writing, as on a slow line, and not by this machine's buffers.
        _listener.Server.SendBufferSize = 8192;
        _listener.Start();
        _serving = ServeAsync();
    }

    public string Url => string.Create(CultureInfo.InvariantCulture, $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}/show/{_name}");

    /// <summary>Completed once a player waits for an answer it does not get.</summary>
    public Task Asked => _asked.Task;

    /// <summary>The byte from which on a read of the file fails.</summary>
    public int BreaksAt { get => _breaksAt; set => _breaksAt = value; }

    public bool IsLetGo => _letGo.Task.IsCompleted;

    /// <summary>From here on nothing is answered.</summary>
    public void Hold() => _held = true;

    /// <summary>What waited is answered, and everything after it.</summary>
    public void LetGo()
    {
        _held = false;
        _letGo.TrySetResult();
    }

    private async Task ServeAsync()
    {
        var answers = new List<Task>();
        try
        {
            while (true)
                answers.Add(AnswerAsync(await _listener.AcceptTcpClientAsync(_stop.Token)));
        }
        catch (OperationCanceledException)
        {
            // Disposed.
        }
        await Task.WhenAll(answers);
    }

    private async Task AnswerAsync(TcpClient client)
    {
        using var open = client;
        try
        {
            var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
            var from = 0;
            while (await reader.ReadLineAsync(_stop.Token) is { Length: > 0 } line)
            {
                if (line.StartsWith("Range: bytes=", StringComparison.OrdinalIgnoreCase))
                    from = int.Parse(line[13..line.IndexOf('-', StringComparison.Ordinal)], CultureInfo.InvariantCulture);
            }
            if (_held)
            {
                _asked.TrySetResult();
                await _letGo.Task.WaitAsync(_stop.Token);
            }
            var head = string.Create(CultureInfo.InvariantCulture,
                $"HTTP/1.1 206 Partial Content\r\nAccept-Ranges: bytes\r\nContent-Range: bytes {from}-{_file.Length - 1}/{_file.Length}\r\n"
                + $"Content-Length: {_file.Length - from}\r\nConnection: close\r\n\r\n");
            await stream.WriteAsync(Encoding.ASCII.GetBytes(head), _stop.Token);
            var end = Math.Min(_file.Length, BreaksAt);
            for (var at = from; at < end; at += PieceBytes)
            {
                await stream.WriteAsync(_file.AsMemory(at, Math.Min(PieceBytes, end - at)), _stop.Token);
                await Task.Delay(1, _stop.Token);
            }
        }
        catch (IOException)
        {
            // The player went to another place, or away.
        }
        catch (OperationCanceledException)
        {
            // Disposed.
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        await _serving;
        _listener.Dispose();
        _stop.Dispose();
    }
}
