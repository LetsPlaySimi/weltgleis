using Weltgleis.Core.Network;

namespace Weltgleis.Geo;

/// <summary>No line can be made of the chosen places. The message is meant for the player.</summary>
public sealed class RouteException(string message) : Exception(message);

/// <summary>Finds the line between two places in a large network and keeps only what is near it.</summary>
public static class RouteCutter
{
    private const double FurthestStation = 3000; // m between the chosen place and the station
    private const double TrackAtStation = 400;   // m, the reach of RouteLine
    private const double Beside = 300;           // m, tracks this close to the line are kept
    private const double Cell = 100;

    public static NetworkData Cut(NetworkData data, GeoPoint from, GeoPoint to)
    {
        var running = data.Ways.Where(w => !w.Service).ToArray();
        var nodes = data.Nodes.ToDictionary(n => n.Id, n => new Point(n.X, n.Z));
        var track = Cells(running.SelectMany(w => Along(w, nodes)), TrackAtStation);
        var start = StationNear(data, track, from, "start");
        var end = StationNear(data, track, to, "destination");
        if (start.Id == end.Id) throw new RouteException($"Start and destination are both {start.Name}.");

        // Sidings only take time here. They come back below.
        var search = data with
        {
            Name = $"{start.Name} – {end.Name}",
            From = start.Name,
            To = end.Name,
            Ways = running,
            // A name may occur twice, for example for the underground station below. Only the chosen one counts.
            Stations = data.Stations.Where(s => s.Id == start.Id || s.Id == end.Id || s.Name != start.Name && s.Name != end.Name).ToArray(),
        };
        if (start.Name == end.Name) throw new RouteException($"Both stations are called {start.Name}.");
        var line = Find(search) ?? Find(search with { Ways = data.Ways })
            ?? throw new RouteException($"No line without reversing found from {start.Name} to {end.Name}.");

        var near = Cells(line.Points.Select(p => line.Graph[p]), Beside);
        bool IsNear(double x, double z) => near.Contains(CellOf(x, z));
        var ways = data.Ways.Where(w => Along(w, nodes).Any(p => IsNear(p.X, p.Z))).ToArray();
        var kept = ways.SelectMany(w => w.Nodes).ToHashSet();
        return search with
        {
            Ways = ways,
            Nodes = data.Nodes.Where(n => kept.Contains(n.Id)).ToArray(),
            Stations = search.Stations.Where(s => s.Id == start.Id || s.Id == end.Id || IsNear(s.X, s.Z)).ToArray(),
            Signals = data.Signals?.Where(s => kept.Contains(s.Id)).ToArray(),
        };
    }

    private static RouteLine? Find(NetworkData data)
    {
        try
        {
            return RouteLine.Between(new TrackGraph(data));
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private static StationData StationNear(NetworkData data, HashSet<(int, int)> track, GeoPoint place, string what)
    {
        var at = Projection.ToLocal(data.OriginLatitude, data.OriginLongitude, place);
        double Distance(StationData s) => (new Point(s.X, s.Z) - at).Length;
        var station = data.Stations.Where(s => track.Contains(CellOf(s.X, s.Z))).MinBy(Distance);
        return station is not null && Distance(station) <= FurthestStation ? station
            : throw new RouteException($"There is no railway station within {FurthestStation / 1000:0} km of the {what}.");
    }

    /// <summary>Places on a way no further apart than a cell. On straight track the nodes may be kilometres apart.</summary>
    private static IEnumerable<Point> Along(WayData way, Dictionary<long, Point> nodes)
    {
        yield return nodes[way.Nodes[0]];
        foreach (var (from, to) in way.Nodes.Zip(way.Nodes.Skip(1)))
        {
            var (a, b) = (nodes[from], nodes[to]);
            var steps = (int)Math.Ceiling((b - a).Length / Cell);
            for (var i = 1; i <= steps; i++) yield return a + (b - a) * ((double)i / steps);
        }
    }

    /// <summary>All cells of a grid within a distance of some points, rounded up to whole cells.</summary>
    private static HashSet<(int, int)> Cells(IEnumerable<Point> points, double distance)
    {
        var reach = (int)Math.Ceiling(distance / Cell);
        var cells = new HashSet<(int, int)>();
        foreach (var (x, z) in points.Select(p => CellOf(p.X, p.Z)).Distinct())
            for (var dx = -reach; dx <= reach; dx++)
                for (var dz = -reach; dz <= reach; dz++)
                    if (dx * dx + dz * dz <= reach * reach) cells.Add((x + dx, z + dz));
        return cells;
    }

    private static (int, int) CellOf(double x, double z) => ((int)Math.Floor(x / Cell), (int)Math.Floor(z / Cell));
}
