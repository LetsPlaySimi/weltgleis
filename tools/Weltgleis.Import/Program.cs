using Weltgleis.Core.Network;
using Weltgleis.Core.Terrain;
using Weltgleis.Geo;

if (args is ["build", var folder, var overviewFile, .. { Length: > 1 } names])
{
    // The same as downloading sections and making a route in the game.
    RailNetwork whole;
    using (var stream = File.OpenRead(overviewFile)) whole = RailNetwork.Read(stream);
    var stops = names.Select(n => whole.Stations.FirstOrDefault(s => s.Name == n)?.Id
        ?? throw new ArgumentException($"There is no station called {n}.")).ToList();
    var sections = new SectionStore(Path.Combine(folder, "network"), Path.Combine(folder, "cache", "dem"));
    var printer = new Printer(System.Diagnostics.Stopwatch.StartNew());
    try
    {
        var downloader = new SectionDownloader(sections, new ServiceAddresses());
        downloader.Want(whole.Connect(stops) ?? throw new RouteException("These stations are not connected."), whole);
        await downloader.DownloadAsync(printer, default);
        var info = await new RouteBuilder(new RouteStore(Path.Combine(folder, "routes")), sections, new ServiceAddresses())
            .BuildAsync(stops, printer, default);
        Console.WriteLine($"{info.Id}: {info.Name}, {info.Length / 1000:F1} km\n{info.Attribution}");
        return 0;
    }
    catch (Exception e) when (e is RouteException or DownloadException)
    {
        Console.Error.WriteLine(e.Message);
        return 1;
    }
}

if (args is ["network", var target, .. var answers])
{
    // The overview map that comes with the game, see docs/world.md.
    var overview = new RailNetworkBuilder();
    foreach (var answer in answers)
    {
        using var stream = File.OpenRead(answer);
        using var document = System.Text.Json.JsonDocument.Parse(stream);
        overview.Add(document);
    }
    var map = overview.Build();
    using (var file = File.Create(target)) map.Write(file);
    Console.WriteLine($"{map.Stations.Length} stations, {map.Sections.Length} sections, "
        + $"{map.Sections.Sum(s => s.Length) / 1000:F0} km, {new FileInfo(target).Length / 1024} KiB, map data of {map.Date}.");
    return 0;
}

if (args is ["land", var routeFile, .. { Length: > 0 } landAnswers])
{
    // Adds what stands and grows beside the line to a finished route.
    var route = NetworkData.FromJson(File.ReadAllText(routeFile));
    TerrainGrid ground;
    using (var stream = File.OpenRead(Path.ChangeExtension(routeFile, ".terrain"))) ground = TerrainGrid.Read(stream);
    var land = new LandReader(route.OriginLatitude, route.OriginLongitude);
    foreach (var answer in landAnswers) land.Add(File.ReadAllText(answer));
    var scenery = land.Build(route, ground);
    var sceneryFile = Path.ChangeExtension(routeFile, ".scenery");
    using (var stream = File.Create(sceneryFile)) scenery.Write(stream);
    Console.WriteLine($"{scenery.Buildings.Count} buildings, {scenery.Trees.Count} single trees, {scenery.Roads.Count} roads, {scenery.Platforms.Count} platforms, {new FileInfo(sceneryFile).Length / 1024} KiB.");
    return 0;
}

var arguments = args.ToList();
string? Option(string name)
{
    var i = arguments.IndexOf(name);
    if (i < 0 || i + 1 >= arguments.Count) return null;
    var value = arguments[i + 1];
    arguments.RemoveRange(i, 2);
    return value;
}

var dem = Option("--dem");
var source = DemSource.Find(Option("--source") ?? "nrw");
var waterFile = Option("--water");
var margin = double.Parse(Option("--margin") ?? "600", System.Globalization.CultureInfo.InvariantCulture);
var download = arguments.Remove("--download");
if (arguments.Count != 5 || source is null)
{
    Console.Error.WriteLine(
        "Usage: build <folder> <network.json.gz> <start> [<via> ...] <destination>\n"
        + "   or: network <network.json.gz> <overpass.json> ...\n"
        + "   or: land <route.json> <overpass.json> ...\n"
        + "   or: <overpass.json> <route.json> <route name> <from station> <to station>\n"
        + "       [--dem <folder> [--source nrw|rp] [--download] [--water <overpass.json>] [--margin <metres>]]");
    return 1;
}

var data = OsmImporter.Import(File.ReadAllText(arguments[0]), arguments[2], arguments[3], arguments[4]);
var output = arguments[1];
if (dem is not null)
{
    var tiles = new DemTiles(dem, source);
    if (download)
    {
        using var downloader = new Downloader();
        var there = await tiles.ListAsync(downloader, default);
        foreach (var tile in HeightImporter.Area(data, margin).Select(p => DemTiles.TileAt(p.Latitude, p.Longitude)).Distinct())
            if (there.Contains(tile)) await tiles.FetchAsync(downloader, tile, default);
            else Console.WriteLine($"No height tile for {tile.East}/{tile.North} from this source.");
    }
    var water = waterFile is null
        ? null
        : WaterAreas.FromOverpass(File.ReadAllText(waterFile), data.OriginLatitude, data.OriginLongitude);
    var (network, terrain) = new HeightImporter(tiles).Import(data, water, margin);
    data = network;
    var terrainFile = Path.ChangeExtension(output, ".terrain");
    using var stream = File.Create(terrainFile);
    terrain.Write(stream);
    Console.WriteLine($"Terrain {terrain.Columns} x {terrain.Rows} at {terrain.Cell} m, {stream.Length / 1024} KiB.");
    var samples = data.Ways.SelectMany(w => w.Ground!).ToList();
    Console.WriteLine($"Ground heights: {samples.Count(h => h is not null)} of {samples.Count} known.");
}

var line = RouteLine.Between(new TrackGraph(data));
File.WriteAllText(output, data.ToJson());
Console.WriteLine($"{data.Ways.Length} ways, {data.Nodes.Length} nodes, {data.Stations.Length} stations, "
    + $"{data.Signals?.Length ?? 0} signals.");
if (data.Walls is { } walls)
    Console.WriteLine($"{walls.Count(w => !w.Cut)} walls holding up the line, {walls.Count(w => w.Cut)} in cuttings.");
Console.WriteLine($"Route {arguments[3]} - {arguments[4]}: {(line.Destination - line.Origin) / 1000:F2} km, "
    + $"{data.Ways.Count(w => w.Tunnel)} ways in tunnels.");
return 0;

internal sealed class Printer(System.Diagnostics.Stopwatch clock) : IProgress<BuildProgress>
{
    public void Report(BuildProgress p) =>
        Console.WriteLine($"{clock.Elapsed.TotalSeconds,6:F1} s {p.Fraction,5:P0} {p.Received / 1_000_000,5} MB  {p.Stage}");
}
