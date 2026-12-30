using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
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

    // A line of 5 km to the north on the open sea, where there is no terrain model, with a station in the middle. A
    // siding lies next to it, another line 2 km to the east, and the first station also has an underground station of
    // the same name. In the middle a branch comes in from the south-west: from there trains can only go on northwards.
    private const string Railways = """
        { "elements": [
          { "type": "way", "id": 1, "nodes": [1, 2, 8, 9, 3], "tags": { "railway": "rail" },
            "geometry": [ { "lat": 40.000, "lon": -40 }, { "lat": 40.020, "lon": -40 }, { "lat": 40.0215, "lon": -40 }, { "lat": 40.030, "lon": -40 }, { "lat": 40.050, "lon": -40 } ] },
          { "type": "way", "id": 2, "nodes": [4, 5], "tags": { "railway": "rail", "service": "siding" },
            "geometry": [ { "lat": 40.010, "lon": -40.0001 }, { "lat": 40.012, "lon": -40.0001 } ] },
          { "type": "way", "id": 3, "nodes": [6, 7], "tags": { "railway": "rail" },
            "geometry": [ { "lat": 40.000, "lon": -39.976 }, { "lat": 40.050, "lon": -39.976 } ] },
          { "type": "way", "id": 4, "nodes": [20, 21, 8], "tags": { "railway": "rail" },
            "geometry": [ { "lat": 40.000, "lon": -40.012 }, { "lat": 40.017, "lon": -40.0012 }, { "lat": 40.0215, "lon": -40 } ] },
          { "type": "node", "id": 8, "lat": 40.0215, "lon": -40, "tags": { "railway": "switch" } },
          { "type": "node", "id": 10, "lat": 40.0051, "lon": -40, "tags": { "railway": "station", "name": "Süd", "station": "subway" } },
          { "type": "node", "id": 11, "lat": 40.005, "lon": -40, "tags": { "railway": "station", "name": "Süd", "station": "light_rail", "train": "yes" } },
          { "type": "node", "id": 14, "lat": 40.030, "lon": -40, "tags": { "railway": "halt", "name": "Mitte" } },
          { "type": "node", "id": 12, "lat": 40.045, "lon": -40, "tags": { "railway": "halt", "name": "Nord Bf" } },
          { "type": "node", "id": 13, "lat": 40.025, "lon": -39.976, "tags": { "railway": "station", "name": "Elsewhere" } },
          { "type": "node", "id": 15, "lat": 40.001, "lon": -40.0113, "tags": { "railway": "station", "name": "West" } }
        ] }
        """;
    private const long South = 11, Middle = 14, North = 12, West = 15;

    private static RailNetwork Overview()
    {
        var builder = new RailNetworkBuilder();
        using var answer = JsonDocument.Parse(Railways);
        builder.Add(answer);
        builder.Add(answer); // overlapping areas
        return builder.Build();
    }

    private SectionStore Sections => new(Path.Combine(_folder, "network"), Path.Combine(_folder, "cache", "dem"));
    private RouteStore Routes => new(Path.Combine(_folder, "routes"));

    private async Task Download(HttpMessageHandler server, IReadOnlyList<long> stops, CancellationToken cancel = default)
    {
        var overview = Overview();
        var downloader = new SectionDownloader(Sections, new ServiceAddresses(), server);
        downloader.Want(overview.Connect(stops)!, overview);
        await downloader.DownloadAsync(new Log(), cancel);
    }

    private Task<RouteInfo> Build(IReadOnlyList<long> stops, Log? log = null) =>
        new RouteBuilder(Routes, Sections, new ServiceAddresses(), new Server(World)).BuildAsync(stops, log ?? new Log(), default);

    private static HttpResponseMessage World(HttpRequestMessage request) =>
        request.Method == HttpMethod.Get ? Status(HttpStatusCode.NotFound) : Text(Railways);

    private sealed class Log : IProgress<BuildProgress>
    {
        public List<BuildProgress> Steps { get; } = [];
        public void Report(BuildProgress value) => Steps.Add(value);
    }

    [Fact]
    public void TheOverviewHasSectionsFromJunctionToJunction()
    {
        var overview = Overview();
        var names = overview.Stations.ToDictionary(s => s.Id, s => s.Name);
        Assert.Equal(["Mitte-Nord Bf", "Mitte-Süd", "Mitte-West"], overview.Sections
            .Select(s => string.Join('-', s.Stations.Select(id => names[id]).Order())).Order());
        Assert.Equal(1668, overview.Sections.Single(s => s.Stations.Contains(North)).Length, tolerance: 10); // 0.015 degrees

        Assert.Equal([[Middle, South, West]], overview.Reversals);
        Assert.NotNull(overview.Connect([South, Middle, North]));
        Assert.Null(overview.Connect([South, West]));
        Assert.NotNull(overview.Connect([South, West], reversing: true));

        // Without the branch nothing ends in the middle.
        var builder = new RailNetworkBuilder();
        using var answer = JsonDocument.Parse(Railways.Replace("\"id\": 4, \"nodes\": [20, 21, 8], \"tags\": { \"railway\": \"rail\"", "\"id\": 4, \"nodes\": [20, 21, 8], \"tags\": { \"railway\": \"disused\""));
        builder.Add(answer);
        var single = Assert.Single(builder.Build().Sections);
        Assert.Equal([South, Middle, North], single.Stations.OrderBy(id => id == South ? 0 : id == Middle ? 1 : 2));
        Assert.Equal(4448, single.Length, tolerance: 20);

        using var file = new MemoryStream();
        overview.Write(file);
        file.Position = 0;
        var copy = RailNetwork.Read(file);
        Assert.Equal(overview.Stations, copy.Stations);
        Assert.Equal(overview.Sections.Select(s => s.Id), copy.Sections.Select(s => s.Id));
        Assert.Equal(40.030, copy.Sections[0].Points.Concat(copy.Sections[0].Points).Select(p => p.Latitude).MinBy(l => Math.Abs(l - 40.03)), tolerance: 0.002);
    }

    [Fact]
    public async Task OverviewsOfNeighbouringAreasBecomeOne()
    {
        // The line is cut between the two areas; only both together know that the stations are neighbours.
        string Part(int way, string nodes, string from, string to, int station) => $$"""
            { "elements": [ { "type": "way", "id": {{way}}, "nodes": [{{nodes}}], "tags": { "railway": "rail" },
                "geometry": [ { "lat": {{from}}, "lon": 1 }, { "lat": {{to}}, "lon": 1 } ] },
              { "type": "node", "id": {{station}}, "lat": {{(station == 1 ? from : to)}}, "lon": 1, "tags": { "railway": "station", "name": "S{{station}}" } } ] }
            """;
        var store = new OverviewStore(Path.Combine(_folder, "overview"));
        Assert.Null(store.Load());
        await store.AddAsync(new(1, 1, 2, 2), new(), new Log(), default, new Server(_ => Text(Part(1, "1, 2", "1", "2", 1))));
        Assert.Empty(store.Load()!.Sections);
        await store.AddAsync(new(2, 1, 3, 2), new(), new Log(), default, new Server(_ => Text(Part(2, "2, 3", "2", "2.01", 2))));
        Assert.Equal([1L, 2L], Assert.Single(store.Load()!.Sections).Stations);
    }

    [Fact]
    public async Task MakesARouteFromDownloadedSections()
    {
        await Download(new Server(World), [South, North]);
        Assert.Equal(2, Sections.List().Count);
        Assert.All(Sections.List(), s => Assert.True(s.Complete));

        var log = new Log();
        var info = await Build([South, North], log);
        Assert.Equal(("my-sued-nord-bf", "Süd – Nord Bf"), (info.Id, info.Name));
        Assert.Equal(4448, info.Length, tolerance: 10); // 0.04 degrees
        Assert.Equal(info, Assert.Single(Routes.List()));
        var network = Routes.LoadNetwork(info.Id);
        Assert.Equal([1L, 2L, 4L], network.Ways.Select(w => w.Id)); // with the siding, without the other line
        Assert.Equal([11L, 12L, 14L], network.Stations.Select(s => s.Id).Order());
        Assert.Contains("Copernicus", network.Attribution);
        Assert.Contains("OpenStreetMap", network.Attribution);
        Assert.True(Routes.LoadTerrain(info.Id).Columns > 100);
        Assert.Equal(1, log.Steps[^1].Fraction);
        Assert.Equal(log.Steps.Select(s => s.Fraction).Order(), log.Steps.Select(s => s.Fraction));

        Routes.Delete(info.Id);
        Assert.Empty(Routes.List());
    }

    [Fact]
    public async Task ARouteCallsAtTheStationsOnTheWay()
    {
        await Download(new Server(World), [West, North]);
        var info = await Build([West, Middle, North]);
        Assert.Equal("my-west-mitte-nord-bf", info.Id);
        Assert.Equal(["Mitte"], Routes.LoadNetwork(info.Id).Via!);
        Assert.Equal(["West", "Mitte", "Nord Bf"], Routes.LoadNetwork(info.Id).Stops);
    }

    [Fact]
    public async Task SaysWhyARouteIsNotPossible()
    {
        await Download(new Server(World), [West, Middle]);
        async Task Fails(string reason, params long[] stops) =>
            Assert.Contains(reason, (await Assert.ThrowsAsync<RouteException>(() => Build(stops))).Message);
        await Fails("start and a destination", West);
        await Fails("do not connect West and a station that is not downloaded", West, North);
        await Fails("twice", West, Middle, Middle);
        await Download(new Server(World), [South, Middle]);
        await Fails("In Mitte the train would have to change direction", West, Middle, South);
        Assert.Empty(Routes.List());
    }

    [Fact]
    public async Task AnInterruptedDownloadIsRememberedAndReusesWhatIsThere()
    {
        using var stop = new CancellationTokenSource();
        var first = new Server(request =>
        {
            var answer = World(request);
            if (request.Method == HttpMethod.Get) stop.Cancel(); // while the heights are fetched
            return answer;
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Download(first, [South, Middle], stop.Token));
        Assert.False(Assert.Single(Sections.List()).Complete);
        Assert.Empty(Sections.Network().Sections);

        var second = new Server(World);
        await Download(second, [South, Middle]);
        Assert.DoesNotContain(second.Requests, r => r.Method == HttpMethod.Post);
        Assert.Single(Sections.Network().Sections);
    }

    [Fact]
    public async Task SectionsFromBeforeAnExtensionStillWorkAndCanBeUpdated()
    {
        await Download(new Server(World), [South, Middle]);
        Assert.False(Assert.Single(Sections.List()).Outdated);
        Sections.Save(Sections.List()[0] with { Content = 0 });
        Assert.True(Sections.List()[0].Outdated);
        Assert.Single(Sections.Network().Sections);

        var server = new Server(World);
        await Download(server, [South, Middle]);
        Assert.Single(server.Requests, r => r.Method == HttpMethod.Post);
        Assert.False(Sections.List()[0].Outdated);
    }

    [Fact]
    public async Task DeletingASectionKeepsTheHeightsThatOthersNeed()
    {
        await Download(new Server(World), [South, North]);
        await Download(new Server(World), [Middle, West]);
        Assert.Equal(Overview().Reversals, Sections.Network().Reversals);
        Sections.Delete([Overview().Connect([Middle, West])![0].Id]);
        string Tile(string name)
        {
            var file = Path.Combine(_folder, "cache", "dem", name);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, "heights");
            return file;
        }
        var (shared, own, partial, orphan) = (Tile("nrw/shared.tif"), Tile("nrw/own.tif"), Tile("nrw/shared2.tif.part"), Tile("rp/orphan.tif"));
        var (a, b) = (Sections.List()[0], Sections.List()[1]);
        Sections.Save(a with { Heights = ["nrw/shared.tif", "nrw/own.tif"] });
        Sections.Save(b with { Heights = ["nrw/shared.tif", "nrw/shared2.tif"] });

        Sections.Delete([a.Section.Id]);
        Assert.Equal(b.Section.Id, Assert.Single(Sections.List()).Section.Id);
        Assert.True(File.Exists(shared) && File.Exists(partial));
        Assert.False(File.Exists(own) || File.Exists(orphan));
        Assert.Throws<ArgumentException>(() => Sections.Delete(["../routes"]));
    }

    [Fact]
    public async Task AnIncompleteMapAnswerIsNotKept()
    {
        var server = new Server(_ => Text("{ \"elements\": [], \"remark\": \"runtime error: Query timed out\" }"));
        await Assert.ThrowsAsync<DownloadException>(() => Download(server, [South, Middle]));
        Assert.False(Sections.HasMap(Assert.Single(Sections.List()).Section.Id));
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
        Assert.Equal("{}", await downloader.PostAsync(["https://example.org/", "https://example.com/"], [], default));
        Assert.Equal([TimeSpan.FromSeconds(42), TimeSpan.FromSeconds(30)], waits);
        Assert.Equal(["example.org", "example.com", "example.org"], server.Requests.Select(r => r.RequestUri!.Host));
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
