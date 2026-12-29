using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Weltgleis.Core.Network;
using Weltgleis.Geo;

namespace Weltgleis.Core.Tests.Network;

public sealed class RouteBuilderTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("weltgleis-build").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>A server made of a function.</summary>
    private sealed class Server(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            lock (Requests) Requests.Add(request);
            return Task.FromResult(answer(request));
        }
    }

    private static HttpResponseMessage Text(string text) => new(HttpStatusCode.OK) { Content = new StringContent(text) };
    private static HttpResponseMessage Status(HttpStatusCode code) => new(code) { Content = new StringContent("") };
    private static Task NoWait(TimeSpan time, CancellationToken cancel) => Task.CompletedTask;

    // A straight line of 5 km to the north on the open sea, where there is no terrain model. A siding lies next to
    // it, another line 2 km to the east, and the first station also has an underground station of the same name.
    private const string Railways = """
        { "elements": [
          { "type": "way", "id": 1, "nodes": [1, 2, 3], "tags": { "railway": "rail" },
            "geometry": [ { "lat": 40.000, "lon": -40 }, { "lat": 40.020, "lon": -40 }, { "lat": 40.050, "lon": -40 } ] },
          { "type": "way", "id": 2, "nodes": [4, 5], "tags": { "railway": "rail", "service": "siding" },
            "geometry": [ { "lat": 40.010, "lon": -40.0001 }, { "lat": 40.012, "lon": -40.0001 } ] },
          { "type": "way", "id": 3, "nodes": [6, 7], "tags": { "railway": "rail" },
            "geometry": [ { "lat": 40.000, "lon": -39.976 }, { "lat": 40.050, "lon": -39.976 } ] },
          { "type": "node", "id": 10, "lat": 40.0051, "lon": -40, "tags": { "railway": "station", "name": "Süd", "station": "subway" } },
          { "type": "node", "id": 11, "lat": 40.005, "lon": -40, "tags": { "railway": "station", "name": "Süd", "station": "light_rail", "train": "yes" } },
          { "type": "node", "id": 12, "lat": 40.045, "lon": -40, "tags": { "railway": "halt", "name": "Nord Bf" } },
          { "type": "node", "id": 13, "lat": 40.025, "lon": -39.976, "tags": { "railway": "station", "name": "Elsewhere" } }
        ] }
        """;

    private static readonly RouteRequest Request = new(new(40.004, -40.002), new(40.046, -40.001));

    private RouteBuilder Builder(HttpMessageHandler server) =>
        new(new RouteStore(Path.Combine(_folder, "routes")), Path.Combine(_folder, "cache"), new ServiceAddresses(), server);

    private static HttpResponseMessage World(HttpRequestMessage request)
    {
        if (request.Method == HttpMethod.Get) return Status(HttpStatusCode.NotFound);
        var query = WebUtility.UrlDecode(request.Content!.ReadAsStringAsync().Result);
        return Text(query.Contains("water") ? """{ "elements": [] }""" : Railways);
    }

    private sealed class Log : IProgress<BuildProgress>
    {
        public List<BuildProgress> Steps { get; } = [];
        public void Report(BuildProgress value) => Steps.Add(value);
    }

    [Fact]
    public async Task MakesARouteBetweenTwoPlaces()
    {
        var log = new Log();
        var info = await Builder(new Server(World)).BuildAsync(Request, log, default);

        Assert.Equal(("my-sued-nord-bf", "Süd – Nord Bf"), (info.Id, info.Name));
        Assert.Equal(4448, info.Length, tolerance: 10); // 0.04 degrees
        var store = new RouteStore(Path.Combine(_folder, "routes"));
        Assert.Equal(info, Assert.Single(store.List()));
        Assert.Null(store.Interrupted);
        var network = store.LoadNetwork(info.Id);
        Assert.Equal([1L, 2L], network.Ways.Select(w => w.Id)); // with the siding, without the other line
        Assert.Equal([11L, 12L], network.Stations.Select(s => s.Id));
        Assert.Contains("Copernicus", network.Attribution);
        Assert.Contains("OpenStreetMap", network.Attribution);
        Assert.True(store.LoadTerrain(info.Id).Columns > 100);
        Assert.Equal(1, log.Steps[^1].Fraction);
        Assert.Equal(log.Steps.Select(s => s.Fraction).Order(), log.Steps.Select(s => s.Fraction));

        store.Delete(info.Id);
        Assert.Empty(store.List());
    }

    [Fact]
    public async Task AnInterruptedRouteIsRememberedAndReusesWhatWasDownloaded()
    {
        using var stop = new CancellationTokenSource();
        var first = new Server(request =>
        {
            var answer = World(request);
            if (request.Method == HttpMethod.Get) stop.Cancel(); // while the heights are fetched
            return answer;
        });
        var building = Builder(first).BuildAsync(Request, new Log(), stop.Token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => building);
        var store = new RouteStore(Path.Combine(_folder, "routes"));
        Assert.Equal(Request, store.Interrupted);
        Assert.Empty(store.List());

        var second = new Server(World);
        await Builder(second).BuildAsync(store.Interrupted!, new Log(), default);
        Assert.DoesNotContain(second.Requests, r => r.Method == HttpMethod.Post);
        Assert.Null(store.Interrupted);
    }

    [Theory]
    [InlineData(40.004, -40.0, 40.5, -40.0, "km")]                 // too far
    [InlineData(40.004, -40.0, 40.005, -40.0, "too close")]
    [InlineData(40.004, -40.0, 40.045, -39.9, "no railway station")]
    [InlineData(40.004, -40.0, 40.025, -39.976, "No line")]        // the lines are not connected
    public async Task ExplainsWhatIsWrongWithTheChoice(double lat1, double lon1, double lat2, double lon2, string reason)
    {
        var error = await Assert.ThrowsAsync<RouteException>(() =>
            Builder(new Server(World)).BuildAsync(new(new(lat1, lon1), new(lat2, lon2)), new Log(), default));
        Assert.Contains(reason, error.Message);
        Assert.Null(new RouteStore(Path.Combine(_folder, "routes")).Interrupted);
    }

    [Fact]
    public async Task AnIncompleteMapAnswerIsNotKept()
    {
        var server = new Server(_ => Text("""{ "elements": [], "remark": "runtime error: Query timed out" }"""));
        await Assert.ThrowsAsync<DownloadException>(() => Builder(server).BuildAsync(Request, new Log(), default));
        Assert.DoesNotContain(Directory.GetFiles(_folder, "*.json", SearchOption.AllDirectories), f => f.Contains("cache"));
    }

    [Fact]
    public async Task AnInterruptedDownloadContinuesWhereItStopped()
    {
        var content = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Range(0, 1000).Select(i => $"{i:0000}")));
        var file = Path.Combine(_folder, "big");
        var server = new Server(request =>
        {
            var from = (int)(request.Headers.Range?.Ranges.Single().From ?? 0);
            // The first answer breaks off after 1500 bytes.
            var body = request.Headers.Range is null ? new MemoryStream(content, 0, 1500) : new MemoryStream(content, from, content.Length - from);
            var response = new HttpResponseMessage(from > 0 ? HttpStatusCode.PartialContent : HttpStatusCode.OK) { Content = new StreamContent(body) };
            response.Content.Headers.ContentLength = content.Length - from;
            response.Headers.ETag = new EntityTagHeaderValue("\"v1\"");
            return response;
        });
        using var downloader = new Downloader(server, NoWait);
        await downloader.FetchAsync("https://example.org/big", file, default);
        Assert.Equal(content, File.ReadAllBytes(file));
        Assert.Equal(1500, server.Requests[1].Headers.Range!.Ranges.Single().From);
        Assert.Equal("\"v1\"", server.Requests[1].Headers.IfRange!.EntityTag!.Tag);
        Assert.Equal([file], Directory.GetFiles(_folder));
    }

    [Fact]
    public async Task WaitsAsLongAsABusyServerAsks()
    {
        var waits = new List<TimeSpan>();
        var turn = 0;
        var server = new Server(_ =>
        {
            if (turn++ == 1) return Text("<html>too busy</html>");
            if (turn > 2) return Text("{}");
            var busy = Status(HttpStatusCode.TooManyRequests);
            busy.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(42));
            return busy;
        });
        using var downloader = new Downloader(server, (time, _) => { waits.Add(time); return Task.CompletedTask; });
        Assert.Equal("{}", await downloader.PostAsync("https://example.org/", [], default));
        Assert.Equal([TimeSpan.FromSeconds(42), TimeSpan.FromSeconds(30)], waits);
        Assert.All(server.Requests, r => Assert.Equal(Downloader.UserAgent, r.Headers.UserAgent.ToString()));
    }

    [Fact]
    public async Task MapTilesAreKeptAndCheckedOnlyAfterTheyExpire()
    {
        var server = new Server(request =>
        {
            var response = request.Headers.IfNoneMatch.Count > 0 ? Status(HttpStatusCode.NotModified) : Text("png");
            response.Headers.ETag = new EntityTagHeaderValue("\"t\"");
            return response;
        });
        using var tiles = new MapTiles(_folder, "https://example.org/{z}/{x}/{y}.png", server);
        Task<byte[]?> Get() => tiles.GetAsync(3, 4, 2, () => true, default);

        Assert.Null(await tiles.GetAsync(3, 4, 2, () => false, default)); // scrolled away meanwhile
        Assert.Empty(server.Requests);
        Assert.Equal("png"u8.ToArray(), await Get());
        Assert.Equal("png"u8.ToArray(), await Get());
        Assert.Equal("https://example.org/3/4/2.png", Assert.Single(server.Requests).RequestUri!.ToString());
        Assert.Null(server.Requests[0].Headers.Referrer);

        var file = Path.Combine(_folder, "3", "4", "2.png");
        Assert.True(File.GetLastWriteTimeUtc(file) > DateTime.UtcNow.AddDays(6.9));
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(-1));
        Assert.Equal("png"u8.ToArray(), await Get());
        Assert.Equal(2, server.Requests.Count);
        await Get();
        Assert.Equal(2, server.Requests.Count);
    }

    [Fact]
    public void TheWebMapProjectionGoesBothWays()
    {
        var (x, y) = WebMercator.FromGeo(new(51.1965, 6.4462));
        // Tile 14/8485/5470 according to the formula in the OpenStreetMap wiki.
        Assert.Equal((8485, 5470), ((int)(x * 16384), (int)(y * 16384)));
        var back = WebMercator.ToGeo(x, y);
        Assert.Equal(51.1965, back.Latitude, 9);
        Assert.Equal(6.4462, back.Longitude, 9);
        Assert.Equal((0.5, 0.5), WebMercator.FromGeo(new(0, 0)));
    }

    [Theory]
    [InlineData(51.2, 6.4, "Copernicus_DSM_COG_10_N51_00_E006_00_DEM")]
    [InlineData(-33.9, 151.2, "Copernicus_DSM_COG_10_S34_00_E151_00_DEM")]
    [InlineData(40.7, -74.1, "Copernicus_DSM_COG_10_N40_00_W075_00_DEM")]
    public void NamesTheWorldwideHeightTiles(double latitude, double longitude, string name) =>
        Assert.Equal(name, Glo30Tiles.NameOf(latitude, longitude));
}
