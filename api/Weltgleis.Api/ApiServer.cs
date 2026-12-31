using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Weltgleis.Core.Variables;

namespace Weltgleis.Api;

/// <summary>
/// HTTP and WebSocket access to the variable registry, version 1. See docs/api.md.
/// The simulation thread owns the registry: it calls <see cref="Pump"/>, which applies queued writes and
/// publishes a snapshot. Network threads only ever see snapshots. A small own server is used because
/// HttpListener needs administrator rights on Windows to be reachable from the network.
/// </summary>
public sealed partial class ApiServer : IDisposable
{
    private const int MaxRequestBytes = 8192;
    private const int MaxConnections = 16;
    private const int MaxWrongCodes = 20;

    internal sealed record Entry(string Name, string Kind, string Unit, bool Writable, object Value, double? Min, double? Max);
    internal sealed record Values([property: JsonPropertyName("values")] Dictionary<string, object> All);
    private sealed record Write(string Name, double Value, TaskCompletionSource<bool> Done);

    // Values are numbers or texts, see CoreJson for why they are listed.
    [JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
    [JsonSerializable(typeof(Entry[]))]
    [JsonSerializable(typeof(Values))]
    [JsonSerializable(typeof(double))]
    [JsonSerializable(typeof(string))]
    private sealed partial class Json : JsonSerializerContext;

    private readonly VariableRegistry _registry;
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _stop = new();
    private readonly ConcurrentQueue<Write> _writes = new();
    private readonly SemaphoreSlim _connections = new(MaxConnections);
    private readonly bool _lan;
    private volatile Entry[] _snapshot = [];
    private int _wrongCodes;

    public ApiServer(VariableRegistry registry, int port = 8470, bool lan = false, string? pairingCode = null)
    {
        _registry = registry;
        _lan = lan;
        _listener = new TcpListener(lan ? IPAddress.Any : IPAddress.Loopback, port);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        PairingCode = pairingCode ?? NewPairingCode();
        Pump();
        _ = AcceptAsync();
    }

    public int Port { get; }
    /// <summary>Devices other than this computer must send this code.</summary>
    public string PairingCode { get; }

    public static string NewPairingCode() => RandomNumberGenerator.GetInt32(1_000_000).ToString("D6");

    public void Pump()
    {
        while (_writes.TryDequeue(out var write))
            write.Done.TrySetResult(_registry.TryGet(write.Name, out var v) && v!.TryWrite(write.Value));
        _snapshot = _registry.All.Select(v => new Entry(v.Name, v.Kind.ToString().ToLowerInvariant(), v.Unit,
            v.IsWritable, (object?)v.Text ?? v.Value, v.IsWritable ? v.Minimum : null, v.IsWritable ? v.Maximum : null)).ToArray();
    }

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Stop();
    }

    private async Task AcceptAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                if (!_connections.Wait(0)) { client.Dispose(); continue; }
                _ = ServeAsync(client);
            }
            catch (Exception e) when (e is OperationCanceledException or SocketException or ObjectDisposedException)
            {
                if (_stop.IsCancellationRequested) return;
            }
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        try
        {
            using (client)
            {
                var stream = client.GetStream();
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(10));
                var request = await ReadRequestAsync(stream, timeout.Token);
                if (request is null) return;
                await HandleAsync(client, stream, request, timeout.Token);
            }
        }
        catch (Exception e) when (e is IOException or SocketException or OperationCanceledException
            or WebSocketException or JsonException or ObjectDisposedException)
        {
            // A broken or slow client only loses its own connection.
        }
        finally
        {
            _connections.Release();
        }
    }

    private sealed record Request(string Method, string Path, string Query, Dictionary<string, string> Headers, string Body);

    private static async Task<Request?> ReadRequestAsync(Stream stream, CancellationToken token)
    {
        var buffer = new byte[MaxRequestBytes];
        var length = 0;
        int headerEnd;
        while ((headerEnd = buffer.AsSpan(0, length).IndexOf("\r\n\r\n"u8)) < 0)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(length), token);
            if (read == 0) return null;
            length += read;
        }

        var lines = Encoding.ASCII.GetString(buffer, 0, headerEnd).Split("\r\n");
        var first = lines[0].Split(' ');
        if (first.Length < 3) return null;
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(1))
        {
            var colon = line.IndexOf(':');
            if (colon > 0) headers[line[..colon]] = line[(colon + 1)..].Trim();
        }

        var bodyStart = headerEnd + 4;
        var bodyLength = headers.TryGetValue("Content-Length", out var text) && int.TryParse(text, out var n) ? n : 0;
        if (bodyLength < 0 || bodyStart + bodyLength > buffer.Length) return null;
        while (length < bodyStart + bodyLength)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(length), token);
            if (read == 0) return null;
            length += read;
        }

        var target = first[1].Split('?', 2);
        return new Request(first[0], target[0], target.Length > 1 ? target[1] : "", headers,
            Encoding.UTF8.GetString(buffer, bodyStart, bodyLength));
    }

    /// <summary>
    /// Local requests must name this computer as host, so that a website cannot reach the API through a
    /// rebound domain name. Remote requests need the pairing code. Pages from other origins are refused.
    /// </summary>
    private bool IsAllowed(TcpClient client, Request request)
    {
        var host = request.Headers.GetValueOrDefault("Host", "");
        if (request.Headers.TryGetValue("Origin", out var origin) && origin != $"http://{host}") return false;

        var address = ((IPEndPoint)client.Client.RemoteEndPoint!).Address;
        if (IPAddress.IsLoopback(address))
            return host == $"localhost:{Port}" || host == $"127.0.0.1:{Port}" || host == $"[::1]:{Port}";

        if (!_lan || Volatile.Read(ref _wrongCodes) >= MaxWrongCodes) return false;
        if (request.Query.Split('&').Contains($"code={PairingCode}")) return true;
        if (request.Query.Contains("code=")) Interlocked.Increment(ref _wrongCodes);
        return false;
    }

    private async Task HandleAsync(TcpClient client, Stream stream, Request request, CancellationToken token)
    {
        if (!IsAllowed(client, request))
        {
            await RespondAsync(stream, "403 Forbidden", "text/plain", "Forbidden. Check the pairing code.", token);
            return;
        }

        const string variables = "/api/v1/variables";
        if (request is { Method: "GET", Path: "/" })
        {
            using var page = typeof(ApiServer).Assembly.GetManifestResourceStream("index.html")!;
            using var reader = new StreamReader(page);
            await RespondAsync(stream, "200 OK", "text/html; charset=utf-8", await reader.ReadToEndAsync(token), token);
        }
        else if (request is { Method: "GET", Path: variables })
        {
            await RespondAsync(stream, "200 OK", "application/json", JsonSerializer.Serialize(_snapshot, Json.Default.EntryArray), token);
        }
        else if (request.Method == "POST" && request.Path.StartsWith(variables + "/", StringComparison.Ordinal))
        {
            var name = request.Path[(variables.Length + 1)..];
            using var body = JsonDocument.Parse(request.Body);
            if (body.RootElement.ValueKind != JsonValueKind.Object || !body.RootElement.TryGetProperty("value", out var value)
                || value.ValueKind != JsonValueKind.Number)
                await RespondAsync(stream, "400 Bad Request", "text/plain", "Expected {\"value\": number}.", token);
            else if (_snapshot.All(e => e.Name != name))
                await RespondAsync(stream, "404 Not Found", "text/plain", "No such variable.", token);
            else if (await QueueAsync(name, value.GetDouble()).WaitAsync(token))
                await RespondAsync(stream, "204 No Content", "text/plain", "", token);
            else
                await RespondAsync(stream, "409 Conflict", "text/plain", "Read-only or locked.", token);
        }
        else if (request is { Method: "GET", Path: "/api/v1/ws" } && request.Headers.TryGetValue("Sec-WebSocket-Key", out var key))
        {
            var accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
            await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\n"
                + $"Connection: Upgrade\r\nSec-WebSocket-Accept: {accept}\r\n\r\n"), token);
            using var socket = WebSocket.CreateFromStream(stream,
                new WebSocketCreationOptions { IsServer = true, KeepAliveInterval = TimeSpan.FromSeconds(10) });
            await RunSocketAsync(socket);
        }
        else
        {
            await RespondAsync(stream, "404 Not Found", "text/plain", "Not found.", token);
        }
    }

    private static async Task RespondAsync(Stream stream, string status, string type, string body, CancellationToken token)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        var head = $"HTTP/1.1 {status}\r\nContent-Type: {type}\r\nContent-Length: {bytes.Length}\r\n"
            + "Cache-Control: no-store\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head), token);
        await stream.WriteAsync(bytes, token);
    }

    private Task<bool> QueueAsync(string name, double value)
    {
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _writes.Enqueue(new Write(name, value, done));
        return done.Task;
    }

    private async Task RunSocketAsync(WebSocket socket)
    {
        using var closed = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        var sending = SendValuesAsync(socket, closed.Token);
        var buffer = new byte[1024];
        try
        {
            while (socket.State == WebSocketState.Open)
            {
                var message = await socket.ReceiveAsync(buffer, closed.Token);
                if (message.MessageType == WebSocketMessageType.Close || !message.EndOfMessage) break;
                using var json = JsonDocument.Parse(buffer.AsMemory(0, message.Count));
                if (json.RootElement.ValueKind == JsonValueKind.Object
                    && json.RootElement.TryGetProperty("set", out var name) && name.ValueKind == JsonValueKind.String
                    && json.RootElement.TryGetProperty("value", out var value) && value.ValueKind == JsonValueKind.Number)
                    _ = QueueAsync(name.GetString()!, value.GetDouble());
            }
        }
        finally
        {
            closed.Cancel();
            try { await sending; }
            catch (Exception e) when (e is OperationCanceledException or IOException or WebSocketException) { }
        }
    }

    private async Task SendValuesAsync(WebSocket socket, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            var values = _snapshot.ToDictionary(e => e.Name, e => e.Value);
            await socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(new Values(values), Json.Default.Values), WebSocketMessageType.Text, true, token);
            await Task.Delay(100, token);
        }
    }
}
