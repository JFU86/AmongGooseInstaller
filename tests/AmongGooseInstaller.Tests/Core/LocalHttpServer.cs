using System.Net;
using System.Net.Sockets;
using System.Text;

namespace AmongGooseInstaller.Tests.Core;

/// <summary>A request as it arrived at the test server.</summary>
internal sealed record ReceivedRequest(string Method, string Path, IReadOnlyDictionary<string, string> Headers)
{
    public string? Header(string name) => Headers.TryGetValue(name, out var v) ? v : null;
}

/// <summary>Test server response: header, then chunks with pauses; <see cref="HangAfter"/> keeps the connection open.</summary>
internal sealed class Reply
{
    public int Status { get; init; } = 200;
    public string Reason { get; init; } = "OK";
    public string ContentType { get; init; } = "application/octet-stream";
    public Dictionary<string, string> Headers { get; init; } = [];
    public IReadOnlyList<byte[]> Chunks { get; init; } = [];
    public TimeSpan Pause { get; init; }
    /// <summary>Send nothing more after this many chunks and keep the connection open (-1: never).</summary>
    public int HangAfter { get; init; } = -1;
    /// <summary>Do not answer at all (hangs already while connecting).</summary>
    public bool NoResponse { get; init; }
    public bool OmitLength { get; init; }

    public static Reply Ok(byte[] body, string type = "application/zip") => new() { Chunks = [body], ContentType = type };
    public static Reply Error(int status, string reason) => new() { Status = status, Reason = reason, ContentType = "text/plain", Chunks = [Encoding.ASCII.GetBytes(reason)] };
}

/// <summary>Small HTTP/1.1 server on 127.0.0.1 for network tests (no network to the outside).</summary>
internal sealed class LocalHttpServer : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly Func<ReceivedRequest, Reply> _respond;
    private readonly CancellationTokenSource _stop = new();
    private readonly List<TcpClient> _open = [];

    private readonly bool _refuse;

    public LocalHttpServer(Func<ReceivedRequest, Reply> respond) : this(respond, refuse: false) { }

    private LocalHttpServer(Func<ReceivedRequest, Reply> respond, bool refuse)
    {
        _respond = respond;
        _refuse = refuse;
        _listener.Start();
        _ = Task.Run(AcceptLoop);
    }

    /// <summary>
    /// Server that closes every connection immediately without reading the request: stands for "no mod server
    /// reachable". Replaces the assumption that a fixed port (formerly 9) refuses immediately.
    /// </summary>
    public static LocalHttpServer Refusing() => new(_ => throw new InvalidOperationException("Dieser Server antwortet nie."), refuse: true);

    /// <summary>Connections that were accepted (for the refusing server: closed again immediately).</summary>
    public int Accepted => Volatile.Read(ref _accepted);

    private int _accepted;

    public string BaseUrl => $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}";

    public List<ReceivedRequest> Requests { get; } = [];

    private async Task AcceptLoop()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(_stop.Token); }
            catch (Exception) { return; }
            Interlocked.Increment(ref _accepted);
            if (_refuse)
            {
                // Reset the connection hard (RST) so that the client sees a network error immediately
                try { client.Client.LingerState = new LingerOption(true, 0); } catch (Exception) { }
                client.Dispose();
                continue;
            }
            lock (_open) _open.Add(client);
            _ = Task.Run(() => Serve(client));
        }
    }

    private async Task Serve(TcpClient client)
    {
        try
        {
            var stream = client.GetStream();
            var head = new StringBuilder();
            var one = new byte[1];
            while (!head.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
            {
                if (await stream.ReadAsync(one, _stop.Token) != 1) return;
                head.Append((char)one[0]);
            }
            var lines = head.ToString().Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
            var first = lines[0].Split(' ');
            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in lines.Skip(1))
            {
                int colon = line.IndexOf(':');
                if (colon > 0) headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
            }
            var request = new ReceivedRequest(first[0], first[1], headers);
            lock (Requests) Requests.Add(request);

            var reply = _respond(request);
            if (reply.NoResponse)
            {
                await Task.Delay(Timeout.Infinite, _stop.Token);
                return;
            }
            long length = reply.Chunks.Sum(c => (long)c.Length);
            var sb = new StringBuilder();
            sb.Append($"HTTP/1.1 {reply.Status} {reply.Reason}\r\n");
            sb.Append($"Content-Type: {reply.ContentType}\r\n");
            if (!reply.OmitLength) sb.Append($"Content-Length: {length}\r\n");
            foreach (var (k, v) in reply.Headers) sb.Append($"{k}: {v}\r\n");
            sb.Append("Connection: close\r\n\r\n");
            await stream.WriteAsync(Encoding.ASCII.GetBytes(sb.ToString()), _stop.Token);
            await stream.FlushAsync(_stop.Token);
            for (int i = 0; i < reply.Chunks.Count; i++)
            {
                if (i == reply.HangAfter)
                {
                    await Task.Delay(Timeout.Infinite, _stop.Token);
                    return;
                }
                if (i > 0 && reply.Pause > TimeSpan.Zero) await Task.Delay(reply.Pause, _stop.Token);
                await stream.WriteAsync(reply.Chunks[i], _stop.Token);
                await stream.FlushAsync(_stop.Token);
            }
            if (reply.HangAfter == reply.Chunks.Count) await Task.Delay(Timeout.Infinite, _stop.Token);
        }
        catch (Exception)
        {
            // Connection ended or server stopped
        }
        finally
        {
            client.Dispose();
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Stop();
        lock (_open) foreach (var c in _open) c.Dispose();
    }

    /// <summary>Splits data into chunks of equal size.</summary>
    public static IReadOnlyList<byte[]> Split(byte[] data, int parts)
    {
        var list = new List<byte[]>();
        int size = (data.Length + parts - 1) / parts;
        for (int i = 0; i < data.Length; i += size) list.Add(data[i..Math.Min(data.Length, i + size)]);
        return list;
    }
}
