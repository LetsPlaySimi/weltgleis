using Weltgleis.Core.Network;

namespace Weltgleis.Geo;

/// <summary>How far a longer piece of work is.</summary>
/// <param name="Stage">What is happening, for the player.</param>
/// <param name="Fraction">From 0 to 1 over everything; a rough guess.</param>
/// <param name="Received">Bytes downloaded so far.</param>
public readonly record struct BuildProgress(string Stage, double Fraction, long Received);

/// <summary>
/// Makes a drivable route from downloaded sections: finds the line through the chosen stations, keeps the tracks
/// around it and builds the landscape.
/// </summary>
public sealed class RouteBuilder(RouteStore store, SectionStore sections, ServiceAddresses addresses, HttpMessageHandler? handler = null)
{
    /// <summary>Metres along the track. The whole landscape is in memory at once.</summary>
    public const double LongestRoute = 150_000;
    public const double Landscape = 600; // m beside the tracks

    /// <param name="stops">OpenStreetMap numbers of the stations: start, any number on the way, destination.</param>
    public async Task<RouteInfo> BuildAsync(IReadOnlyList<long> stops, IProgress<BuildProgress> progress, CancellationToken cancel)
    {
        using var downloader = new Downloader(handler);
        void Report(string stage, double fraction) => progress.Report(new(stage, fraction, downloader.Received));

        Report("Finding the line", 0.02);
        var (network, water, path) = await Task.Run(() => Prepare(stops), cancel);
        cancel.ThrowIfCancellationRequested();

        // Usually everything is there. Only a route that mixes detailed and coarse heights needs more.
        Report("Checking the heights", 0.3);
        var elevation = await new ElevationStore(downloader, addresses, sections.Heights).PrepareAsync(network, Landscape, _ => { },
            (done, total) => Report("Checking the heights", 0.3 + 0.1 * done / Math.Max(1, total)), cancel);

        Report("Building the landscape", 0.4);
        return await Task.Run(() =>
        {
            var (withHeights, terrain) = new HeightImporter(elevation).Import(network, water, Landscape,
                fraction =>
                {
                    cancel.ThrowIfCancellationRequested();
                    Report("Building the landscape", 0.4 + 0.4 * Math.Min(1, fraction));
                });

            Report("Planting trees and building houses", 0.8);
            var land = new LandReader(network.OriginLatitude, network.OriginLongitude);
            for (var i = 0; i < path.Count; i++)
            {
                foreach (var piece in sections.LoadLand(path[i])) land.Add(piece);
                cancel.ThrowIfCancellationRequested();
                Report("Planting trees and building houses", 0.8 + 0.1 * (i + 1) / path.Count);
            }
            var scenery = land.Build(withHeights, terrain);

            Report("Saving", 0.92);
            var line = RouteLine.Between(new TrackGraph(withHeights));
            var info = store.Save(withHeights, terrain, scenery, line.Destination - line.Origin);
            Report("Ready", 1);
            return info;
        }, cancel);
    }

    /// <returns>The network without heights, its water and the ids of the sections it runs over.</returns>
    private (NetworkData, WaterAreas, IReadOnlyList<string>) Prepare(IReadOnlyList<long> stops)
    {
        var overview = sections.Network();
        string Name(long id) => overview.Stations.FirstOrDefault(s => s.Id == id)?.Name ?? "a station that is not downloaded";
        if (stops.Count < 2) throw new RouteException("Choose a start and a destination.");
        if (stops.Zip(stops.Skip(1)).FirstOrDefault(p => p.First == p.Second) is (not 0, _) twice)
            throw new RouteException($"{Name(twice.First)} is chosen twice in a row.");
        foreach (var (from, to) in stops.Zip(stops.Skip(1)))
            if (overview.Connect([from, to], reversing: true) is null)
                throw new RouteException($"The downloaded sections do not connect {Name(from)} and {Name(to)}. Download what is missing between them.");

        if (overview.Connect(stops) is not { } path)
        {
            var at = Enumerable.Range(1, stops.Count - 2).FirstOrDefault(i => overview.Connect(stops.Skip(i - 1).Take(3).ToList()) is null);
            throw new RouteException(at > 0 && overview.Connect(stops.Skip(at - 1).Take(2).ToList()) is not null
                && overview.Connect(stops.Skip(at).Take(2).ToList()) is not null
                ? $"In {Name(stops[at])} the train would have to change direction. That is not possible yet. End the route there."
                : "On this way the train would have to change direction. That is not possible yet.");
        }
        if (path.Sum(s => s.Length) > LongestRoute * 1.5)
            throw new RouteException($"That is too long. Up to {LongestRoute / 1000:0} km are possible for now.");
        using var map = new MapData(path.Select(s => sections.LoadMap(s.Id)));
        var network = RouteCutter.Cut(OsmImporter.Import(map.Elements, "", "", ""), stops);
        return (network, WaterAreas.FromElements(map.Elements, network.OriginLatitude, network.OriginLongitude), path.Select(s => s.Id).Distinct().ToList());
    }
}
