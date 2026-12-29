using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Weltgleis.Api;
using Weltgleis.Core.Variables;

namespace Weltgleis.Core.Tests;

public sealed class ApiServerTests : IDisposable
{
    private readonly ApiServer _server;
    private readonly HttpClient _client;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _pump;
    private double _lever;

    public ApiServerTests()
    {
        var registry = new VariableRegistry();
        registry.Add(new Variable("cab.lever", VariableKind.Number, "", () => _lever, v => _lever = v, -1, 1));
        registry.Add(new Variable("train.speed", VariableKind.Number, "m/s", () => 12));
        _server = new ApiServer(registry, port: 0);
        _client = new HttpClient { BaseAddress = new Uri($"http://localhost:{_server.Port}") };
        // Stands in for the game loop.
        _pump = Task.Run(async () => { while (!_stop.IsCancellationRequested) { _server.Pump(); await Task.Delay(5); } });
    }

    public void Dispose()
    {
        _stop.Cancel();
        _pump.Wait();
        _server.Dispose();
        _client.Dispose();
    }

    private Task<HttpResponseMessage> Post(string name, string json) =>
        _client.PostAsync($"/api/v1/variables/{name}", new StringContent(json, Encoding.UTF8, "application/json"));

    [Fact]
    public async Task ListsAndWritesVariables()
    {
        using var list = JsonDocument.Parse(await _client.GetStringAsync("/api/v1/variables"));
        Assert.Equal(2, list.RootElement.GetArrayLength());
        Assert.Equal(HttpStatusCode.NoContent, (await Post("cab.lever", """{"value": 0.5}""")).StatusCode);
        Assert.Equal(0.5, _lever);
        Assert.Equal(HttpStatusCode.Conflict, (await Post("train.speed", """{"value": 1}""")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post("nope", """{"value": 1}""")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post("cab.lever", """{"value": "x"}""")).StatusCode);
    }

    [Fact]
    public async Task ForeignOriginsAndHostNamesAreRefused()
    {
        var foreignOrigin = new HttpRequestMessage(HttpMethod.Get, "/api/v1/variables");
        foreignOrigin.Headers.Add("Origin", "http://evil.example");
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(foreignOrigin)).StatusCode);
        var reboundHost = new HttpRequestMessage(HttpMethod.Get, "/api/v1/variables");
        reboundHost.Headers.Host = $"evil.example:{_server.Port}";
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(reboundHost)).StatusCode);
    }

    [Fact]
    public async Task WebSocketSendsValuesAndAcceptsWrites()
    {
        using var socket = new ClientWebSocket();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await socket.ConnectAsync(new Uri($"ws://localhost:{_server.Port}/api/v1/ws"), timeout.Token);
        var buffer = new byte[4096];
        var first = await socket.ReceiveAsync(buffer, timeout.Token);
        using var message = JsonDocument.Parse(buffer.AsMemory(0, first.Count));
        Assert.Equal(12, message.RootElement.GetProperty("values").GetProperty("train.speed").GetDouble());

        await socket.SendAsync("""{"set":"cab.lever","value":-1}"""u8.ToArray(), WebSocketMessageType.Text, true, timeout.Token);
        while (_lever != -1) await Task.Delay(10, timeout.Token);
    }

    [Fact]
    public async Task ServesTheRemoteCabPage() =>
        Assert.Contains("Weltgleis", await _client.GetStringAsync("/"));
}
