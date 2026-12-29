using Weltgleis.Core.Network;

namespace Weltgleis.Geo;

/// <summary>How far the making of a route is.</summary>
/// <param name="Stage">What is happening, for the player.</param>
/// <param name="Fraction">From 0 to 1 over everything; a rough guess.</param>
/// <param name="Received">Bytes downloaded so far.</param>
public readonly record struct BuildProgress(string Stage, double Fraction, long Received);

/// <summary>
/// Makes a drivable route from two places on the map: downloads the railways, finds the line, downloads heights and
/// water, and builds the landscape. Everything downloaded is kept, so an interrupted run continues where it stopped.
/// </summary>
public sealed class RouteBuilder(RouteStore store, string cache, ServiceAddresses addresses, HttpMessageHandler? handler = null)
{
    /// <summary>In a straight line. Longer routes need more memory than a common graphics card has.</summary>
    public const double LongestDistance = 30_000;
    private const double ShortestDistance = 1000;
    private const double Landscape = 600; // m beside the tracks

    public async Task<RouteInfo> BuildAsync(RouteRequest request, IProgress<BuildProgress> progress, CancellationToken cancel)
    {
        var distance = request.From.DistanceTo(request.To);
        if (distance > LongestDistance)
            throw new RouteException($"That is {distance / 1000:0} km. Up to {LongestDistance / 1000:0} km are possible for now.");
        if (distance < ShortestDistance) throw new RouteException("Start and destination are too close together.");
        if (Math.Abs(request.From.Longitude - request.To.Longitude) > 180)
            throw new RouteException("Routes across the date line are not possible yet.");

        store.Interrupted = request;
        using var downloader = new Downloader(handler);
        void Report(string stage, double fraction) => progress.Report(new(stage, fraction, downloader.Received));
        var overpass = new OverpassClient(downloader, addresses.Overpass, Path.Combine(cache, "osm"));

        NetworkData network;
        try
        {
            Report("Downloading the railway map", 0.02);
            // Railways rarely go straight, so the area is larger than the two places.
            var area = GeoBox.Around([request.From, request.To], Math.Clamp(distance * 0.3, 3000, 8000));
            var railways = await overpass.RailwaysAsync(area, cancel);
            Report("Finding the line", 0.15);
            network = await Task.Run(() => RouteCutter.Cut(OsmImporter.Import(railways, "", "", ""), request.From, request.To), cancel);
        }
        catch (Exception e) when (e is RouteException or InvalidDataException)
        {
            // Trying the same again would not help.
            store.Interrupted = null;
            throw e as RouteException ?? new RouteException("There are no railways in this area.");
        }

        Report("Downloading rivers and lakes", 0.2);
        var places = network.Nodes
            .Select(n => Projection.ToGeo(network.OriginLatitude, network.OriginLongitude, new Point(n.X, n.Z)));
        var water = await overpass.WaterAsync(GeoBox.Around(places, Landscape), cancel);

        Report("Downloading heights", 0.25);
        var elevation = await new ElevationStore(downloader, addresses, Path.Combine(cache, "dem"))
            .PrepareAsync(network, Landscape,
                (done, total) => Report($"Downloading heights, file {Math.Min(done + 1, total)} of {total}", 0.25 + 0.55 * done / Math.Max(1, total)),
                cancel);

        Report("Building the landscape", 0.82);
        var info = await Task.Run(() =>
        {
            var areas = WaterAreas.FromOverpass(water, network.OriginLatitude, network.OriginLongitude);
            var (withHeights, terrain) = new HeightImporter(elevation).Import(network, areas, Landscape);
            cancel.ThrowIfCancellationRequested();
            var line = RouteLine.Between(new TrackGraph(withHeights));
            Report("Saving", 0.97);
            return store.Save(withHeights, terrain, line.Destination - line.Origin);
        }, cancel);
        store.Interrupted = null;
        Report("Ready", 1);
        return info;
    }
}
