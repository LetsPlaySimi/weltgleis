using Weltgleis.Core.Network;
using Weltgleis.Geo;

if (args is ["build", var folder, var a, var b])
{
    // The same as choosing two places on the world map of the game.
    GeoPoint Place(string text) => text.Split(',').Select(t => double.Parse(t, System.Globalization.CultureInfo.InvariantCulture))
        .ToArray() is [var latitude, var longitude] ? new(latitude, longitude) : throw new FormatException(text);
    var builder = new RouteBuilder(new RouteStore(Path.Combine(folder, "routes")), Path.Combine(folder, "cache"), new ServiceAddresses());
    var clock = System.Diagnostics.Stopwatch.StartNew();
    try
    {
        var info = await builder.BuildAsync(new(Place(a), Place(b)), new Printer(clock), default);
        Console.WriteLine($"{info.Id}: {info.Name}, {info.Length / 1000:F1} km\n{info.Attribution}");
        return 0;
    }
    catch (Exception e) when (e is RouteException or DownloadException)
    {
        Console.Error.WriteLine(e.Message);
        return 1;
    }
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
        "Usage: build <folder> <latitude,longitude> <latitude,longitude>\n"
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
