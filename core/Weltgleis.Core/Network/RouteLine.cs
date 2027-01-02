using Weltgleis.Core.Track;

namespace Weltgleis.Core.Network;

/// <summary>
/// The line the train runs on: a route through the network. The destination can be changed while driving;
/// the part up to the train stays as it is, so the switches ahead are set and nothing under the train moves.
/// </summary>
public sealed class RouteLine : ILine
{
    private const double BehindStart = 300, BeyondDestination = 400; // m of track kept at both ends
    private const double CurveWindow = 10;                           // m, to each side for the radius
    private const double LongestGap = 200, AtStart = 20;            // m without catenary, see HasCatenary
    private const double StationReach = 300;                         // m beside the line where a station still belongs to it (estimate)
    private const double SwitchMargin = 10;                          // m, switches closer than this stay

    private readonly RoutePlanner _planner;
    private List<int> _points;
    private double[] _distances = [];
    private int _destination;
    private IReadOnlyList<(string Name, double Distance)>? _stations;

    private RouteLine(TrackGraph graph, List<int> points, int destination)
    {
        Graph = graph;
        _planner = new RoutePlanner(graph);
        (_points, _destination) = (points, destination);
        Measure();
    }

    public TrackGraph Graph { get; }
    /// <summary>Raised when the route ahead changes.</summary>
    public event Action? Changed;

    public IReadOnlyList<int> Points => _points;
    public double Start => 0;
    public double End => _distances[^1];
    /// <summary>Distance along the route of one of <see cref="Points"/>.</summary>
    public double DistanceOf(int index) => _distances[index];
    /// <summary>Distance along the route where the destination is.</summary>
    public double Destination => _distances[_destination];
    public int DestinationPoint => _points[_destination];
    /// <summary>Distance along the route where the start station is.</summary>
    public double Origin { get; private init; }

    /// <summary>The route between the two default stations of the network, by way of those in between.</summary>
    public static RouteLine Between(TrackGraph graph)
    {
        var planner = new RoutePlanner(graph);
        var best = Plan(graph, planner, graph.Data.Stops);
        if (best is null) throw new InvalidOperationException($"No route from {graph.Data.From} to {graph.Data.To}.");

        var behind = new List<int> { best[1], best[0] };
        planner.Extend(behind, BehindStart);
        behind.Reverse();
        var points = behind.Concat(best.Skip(2)).ToList();
        var origin = behind.Count - 2;
        var destination = points.Count - 1;
        planner.Extend(points, BeyondDestination);
        var line = new RouteLine(graph, points, destination);
        return new RouteLine(graph, points, destination) { Origin = line._distances[origin] };
    }

    /// <summary>The stations along the line in the order of the way.</summary>
    public IReadOnlyList<(string Name, double Distance)> Stations => _stations ??= Graph.Data.Stations.Select(station =>
    {
        var place = new Point(station.X, station.Z);
        var nearest = Enumerable.Range(0, _points.Count).MinBy(i => (Graph[_points[i]] - place).Length);
        return (station.Name, Distance: _distances[nearest], Beside: (Graph[_points[nearest]] - place).Length);
    }).Where(s => s.Beside < StationReach).OrderBy(s => s.Distance).Select(s => (s.Name, s.Distance)).ToList();

    /// <summary>The first station beyond a place on the line, or null after the last one.</summary>
    public (string Name, double Distance)? NextStation(double distance) =>
        Stations.Where(s => s.Distance > distance).Select(s => ((string, double)?)s).FirstOrDefault();

    /// <summary>The name of the station at a place on the line, or nothing out on the open line.</summary>
    public string StationNear(double distance) =>
        Stations.Where(s => Math.Abs(s.Distance - distance) < StationReach).OrderBy(s => Math.Abs(s.Distance - distance)).Select(s => s.Name).FirstOrDefault("");

    /// <summary>Whether a train can call at these stations one after the other without reversing.</summary>
    public static bool CanRun(TrackGraph graph, IReadOnlyList<string> stations) =>
        Plan(graph, new RoutePlanner(graph), stations) is not null;

    private static List<int>? Plan(TrackGraph graph, RoutePlanner planner, IReadOnlyList<string> stations)
    {
        var near = stations.Select(name => Near(graph, Station(graph, name))).ToList();
        var targets = near.Skip(1).Select(points =>
        {
            var costs = points.ToDictionary(c => c.Point, c => 5 * c.Distance);
            return (Func<int, double?>)(p => costs.TryGetValue(p, out var c) ? c : null);
        }).ToList();
        var starts = near[0].SelectMany(s => graph.Neighbours(s.Point)
            .Where(next => !graph.Way(s.Point, next).Service)
            .Select(next => (s.Point, next, 5 * s.Distance + planner.Cost(s.Point, next))));
        return planner.Find(starts, targets);
    }

    /// <summary>Plans a new destination ahead of the train. Returns false if it cannot be reached.</summary>
    public bool TrySetDestination(int target, double trainFront)
    {
        var keep = 1;
        while (keep < _points.Count - 1 && _distances[keep] < trainFront + SwitchMargin) keep++;
        var goal = _graphPoint(target);
        var path = _planner.Find(_points[keep - 1], _points[keep],
            p => (Graph[p] - goal).Length < TrackGraph.Spacing ? (Graph[p] - goal).Length : null);
        if (path is null) return false;
        var points = _points.Take(keep - 1).Concat(path).ToList();
        _destination = points.Count - 1;
        _planner.Extend(points, BeyondDestination);
        _points = points;
        Measure();
        Changed?.Invoke();
        return true;

        Point _graphPoint(int i) => Graph[i];
    }

    public TrackPose PoseAt(double distance)
    {
        var (i, t) = Locate(distance);
        var (a, b) = (Graph[_points[i]], Graph[_points[i + 1]]);
        var p = a + (b - a) * t;
        var heading = HeadingAt(i) + Turn(HeadingAt(i), HeadingAt(i + 1)) * t;
        var (low, high) = (Graph.Height(_points[i]), Graph.Height(_points[i + 1]));
        return new TrackPose(p.X, low + (high - low) * t, p.Z, heading, GradientAt(distance));
    }

    public double GradientAt(double distance)
    {
        var i = Locate(distance).Index;
        return (Graph.Height(_points[i + 1]) - Graph.Height(_points[i])) / (_distances[i + 1] - _distances[i]);
    }

    public double CurveRadiusAt(double distance)
    {
        var turn = Math.Abs(Turn(PoseAt(distance - CurveWindow).Heading, PoseAt(distance + CurveWindow).Heading));
        return turn < 2 * CurveWindow / 20000 ? double.PositiveInfinity : 2 * CurveWindow / turn;
    }

    public bool IsElectrifiedAt(double distance) => WayAt(distance).Way.Electrified;

    /// <summary>
    /// Whether an electric train can run from the start to the destination. Short gaps do not count: the train
    /// rolls through them, and often only the map has them.
    /// </summary>
    public bool HasCatenary()
    {
        var gap = 0.0;
        for (var i = 1; i < _points.Count; i++)
        {
            if (_distances[i] <= Origin || _distances[i - 1] >= Destination) continue;
            gap = Graph.Way(_points[i - 1], _points[i]).Electrified ? 0 : gap + _distances[i] - _distances[i - 1];
            if (gap > LongestGap || gap > 0 && _distances[i] - Origin < AtStart) return false;
        }
        return true;
    }

    /// <summary>The track at a distance, and whether the route runs in its node order there.</summary>
    public (Core.Network.WayData Way, bool Forward) WayAt(double distance)
    {
        var i = Locate(distance).Index;
        return (Graph.Way(_points[i], _points[i + 1]), Graph.IsForward(_points[i], _points[i + 1]));
    }

    /// <summary>Speed limit in m/s at a distance, 0 if the map does not say.</summary>
    public double SpeedLimitAt(double distance)
    {
        var (way, forward) = WayAt(distance);
        return forward ? way.SpeedForward : way.SpeedBackward;
    }

    /// <summary>The next place ahead where the limit drops, or null.</summary>
    public (double Distance, double Speed)? NextSpeedDrop(double from)
    {
        var last = SpeedLimitAt(from);
        for (var i = Locate(from).Index + 1; i < _points.Count - 1; i++)
        {
            var limit = SpeedLimitAt(_distances[i] + 0.01);
            if (limit > 0 && (last == 0 || limit < last)) return (_distances[i], limit);
            if (limit > 0) last = limit;
        }
        return null;
    }

    private void Measure()
    {
        _distances = new double[_points.Count];
        _stations = null;
        for (var i = 1; i < _points.Count; i++)
            _distances[i] = _distances[i - 1] + (Graph[_points[i]] - Graph[_points[i - 1]]).Length;
    }

    private (int Index, double Fraction) Locate(double distance)
    {
        var i = Array.BinarySearch(_distances, distance);
        if (i < 0) i = ~i - 1;
        i = Math.Clamp(i, 0, _points.Count - 2);
        return (i, Math.Clamp((distance - _distances[i]) / (_distances[i + 1] - _distances[i]), 0, 1));
    }

    private double HeadingAt(int i)
    {
        var d = Graph[_points[Math.Min(i + 1, _points.Count - 1)]] - Graph[_points[Math.Max(i - 1, 0)]];
        return Math.Atan2(-d.X, -d.Z);
    }

    private static double Turn(double from, double to) => Math.IEEERemainder(to - from, 2 * Math.PI);

    private static StationData Station(TrackGraph graph, string name) =>
        graph.Data.Stations.FirstOrDefault(s => s.Name == name)
        ?? throw new InvalidOperationException($"The network has no station '{name}'.");

    /// <summary>Running-line points close to a station, with their distance to it.</summary>
    private static List<(int Point, double Distance)> Near(TrackGraph graph, StationData station)
    {
        var at = new Point(station.X, station.Z);
        foreach (var radius in new double[] { 60, 150, 400 })
        {
            var found = Enumerable.Range(0, graph.Count)
                .Where(i => (graph[i] - at).Length < radius && graph.Neighbours(i).Any(n => !graph.Way(i, n).Service))
                .Select(i => (i, (graph[i] - at).Length))
                .ToList();
            if (found.Count > 0) return found;
        }
        throw new InvalidOperationException($"No track near {station.Name}.");
    }
}
