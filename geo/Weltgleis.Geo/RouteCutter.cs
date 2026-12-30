using Weltgleis.Core.Network;

namespace Weltgleis.Geo;

/// <summary>No line can be made of the chosen places. The message is meant for the player.</summary>
public sealed class RouteException(string message) : Exception(message);

/// <summary>Finds the line through some stations in a larger network and keeps only what is near it.</summary>
public static class RouteCutter
{
    private const double Beside = 300; // m, tracks this close to the line are kept
    private const double Cell = 100;

    /// <param name="stops">Numbers of the stations: start, any number on the way, destination.</param>
    public static NetworkData Cut(NetworkData data, IReadOnlyList<long> stops)
    {
        var nodes = data.Nodes.ToDictionary(n => n.Id, n => new Point(n.X, n.Z));
        var chosen = stops.Select(id => data.Stations.FirstOrDefault(s => s.Id == id)
            ?? throw new RouteException("The downloaded map does not have one of the stations. Delete the section and download it again.")).ToList();
        foreach (var name in chosen.DistinctBy(s => s.Id).GroupBy(s => s.Name).Where(g => g.Count() > 1))
            throw new RouteException($"Two of the stations are called {name.Key}.");

        // Sidings only take time here. They come back below.
        var names = chosen.Select(s => s.Name).ToList();
        var search = data with
        {
            Name = string.Join(" – ", names),
            From = names[0],
            To = names[^1],
            Via = names.Count > 2 ? names[1..^1].ToArray() : null,
            Ways = data.Ways.Where(w => !w.Service).ToArray(),
            // A name may occur twice, for example for the underground station below. Only the chosen one counts.
            Stations = data.Stations.Where(s => stops.Contains(s.Id) || !names.Contains(s.Name)).ToArray(),
        };
        var graph = new TrackGraph(search);
        if (graph.RunsOnLeft()) graph = new TrackGraph(search = search with { KeepLeft = true });
        var line = Find(graph) ?? Find(new TrackGraph(search with { Ways = data.Ways }))
            ?? throw new RouteException(Explain(graph));

        var near = Cells(line.Points.Select(p => line.Graph[p]), Beside);
        bool IsNear(double x, double z) => near.Contains(CellOf(x, z));
        var ways = data.Ways.Where(w => Along(w, nodes).Any(p => IsNear(p.X, p.Z))).ToArray();
        var kept = ways.SelectMany(w => w.Nodes).ToHashSet();
        return search with
        {
            Ways = ways,
            Nodes = data.Nodes.Where(n => kept.Contains(n.Id)).ToArray(),
            Stations = search.Stations.Where(s => stops.Contains(s.Id) || IsNear(s.X, s.Z)).ToArray(),
            Signals = data.Signals?.Where(s => kept.Contains(s.Id)).ToArray(),
            Crossings = data.Crossings?.Select(c => c with { Nodes = c.Nodes.Where(kept.Contains).ToArray() })
                .Where(c => c.Nodes.Length > 0).ToArray(),
        };
    }

    private static RouteLine? Find(TrackGraph graph)
    {
        try
        {
            return RouteLine.Between(graph);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Tells the player where it does not go on.</summary>
    private static string Explain(TrackGraph graph)
    {
        var names = graph.Data.Stops;
        for (var i = 1; i < names.Count; i++)
            if (!RouteLine.CanRun(graph, [names[i - 1], names[i]]))
                return $"No train can run from {names[i - 1]} to {names[i]} without changing direction on the way.";
        for (var i = 1; i + 1 < names.Count; i++)
            if (!RouteLine.CanRun(graph, [names[i - 1], names[i], names[i + 1]]))
                return $"In {names[i]} the train would have to change direction. That is not possible yet. End the route there.";
        return $"No line without changing direction found from {names[0]} to {names[^1]}.";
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
