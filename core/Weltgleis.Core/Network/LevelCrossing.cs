using Weltgleis.Core.Simulation;
using Weltgleis.Core.Variables;

namespace Weltgleis.Core.Network;

/// <summary>How long a level crossing takes. Estimates; the real times differ by country and road.</summary>
public sealed record CrossingTimes
{
    /// <summary>s before the train arrives at the highest speed allowed on the way there.</summary>
    public double Approach { get; init; } = 40;
    /// <summary>s with lights only, before the barriers move.</summary>
    public double Warning { get; init; } = 8;
    /// <summary>s that the barriers take to move down or up.</summary>
    public double Moving { get; init; } = 7;
}

/// <summary>
/// A place where a road crosses the tracks. It closes when a train comes on the route that is set, whatever track
/// that is, and opens behind it.
/// </summary>
public sealed class LevelCrossing
{
    private double _warned;

    internal LevelCrossing(CrossingData data, int[] points) => (Data, Points) = (data, points);

    public CrossingData Data { get; }
    /// <summary>The nearest graph point of each track that it crosses, in the order of <see cref="CrossingData.Nodes"/>.</summary>
    public IReadOnlyList<int> Points { get; }
    /// <summary>Where the route crosses the road, or null if it does not.</summary>
    public double? RouteDistance { get; internal set; }
    /// <summary>The road is asked to stop.</summary>
    public bool Warning { get; private set; }
    /// <summary>0 with open barriers, 1 when they are down.</summary>
    public double Closed { get; private set; }

    internal void Advance(bool trainComes, CrossingTimes times, double step)
    {
        _warned = trainComes ? _warned + step : 0;
        Closed = Math.Clamp(Closed + (_warned > times.Warning ? step : trainComes ? 0 : -step) / times.Moving, 0, 1);
        Warning = trainComes || Closed > 0;
    }
}

/// <summary>All level crossings of a network and what the train does to them.</summary>
public sealed class LevelCrossings
{
    private const double Beyond = 10;       // m past the road when it opens again
    private const double SlowestLine = 14;  // m/s, taken where the map has no speed limit (estimate)

    private readonly RouteLine _route;
    private readonly CrossingTimes _times;

    public LevelCrossings(RouteLine route, CrossingTimes? times = null)
    {
        (_route, _times) = (route, times ?? new());
        All = Find(route.Graph);
        route.Changed += Locate;
        Locate();
    }

    public IReadOnlyList<LevelCrossing> All { get; }

    /// <summary>The next one on the route, or null.</summary>
    public LevelCrossing? Next(double from) =>
        All.Where(c => c.RouteDistance > from).MinBy(c => c.RouteDistance);

    /// <summary>Lets the time pass for all crossings.</summary>
    /// <param name="front">Where the front of the train is.</param>
    /// <param name="length">Length of the train in metres.</param>
    /// <param name="speed">In m/s, negative when running backwards.</param>
    /// <param name="step">In seconds.</param>
    public void Update(double front, double length, double speed, double step)
    {
        foreach (var crossing in All)
        {
            var comes = false;
            if (crossing.RouteDistance is { } at)
            {
                var ahead = speed < -0.1 ? front - length - at : at - front;
                var limit = Math.Max(_route.SpeedLimitAt(at), SlowestLine);
                comes = at >= front - length - Beyond && at <= front + Beyond
                    || ahead > 0 && ahead < Math.Max(limit, Math.Abs(speed)) * _times.Approach;
            }
            crossing.Advance(comes, _times, step);
        }
    }

    private void Locate()
    {
        var at = new Dictionary<int, double>();
        var distance = 0.0;
        for (var i = 0; i < _route.Points.Count; i++)
        {
            if (i > 0) distance += (_route.Graph[_route.Points[i]] - _route.Graph[_route.Points[i - 1]]).Length;
            at.TryAdd(_route.Points[i], distance);
        }
        foreach (var crossing in All)
            crossing.RouteDistance = crossing.Points.Where(at.ContainsKey).Select(p => (double?)at[p]).FirstOrDefault();
    }

    /// <summary>Finds the tracks that belong to the crossings of the route file.</summary>
    public static IReadOnlyList<LevelCrossing> Find(TrackGraph graph)
    {
        if (graph.Data.Crossings is not { Length: > 0 } crossings) return [];
        var nodes = graph.Data.Nodes.ToDictionary(n => n.Id);
        var found = new List<LevelCrossing>();
        foreach (var crossing in crossings)
        {
            var near = crossing.Nodes.Where(nodes.ContainsKey)
                .Select(id => graph.Nearest(new(nodes[id].X, nodes[id].Z))).OfType<int>().ToArray();
            if (near.Length > 0) found.Add(new LevelCrossing(crossing, near));
        }
        return found;
    }
}

/// <summary>Publishes the level crossings in the variable registry.</summary>
public static class CrossingVariables
{
    public static void Register(VariableRegistry registry, LevelCrossings crossings, TrainSimulation train)
    {
        registry.Add(new Variable("track.crossing.next.distance", VariableKind.Number, "m",
            () => crossings.Next(train.Position)?.RouteDistance - train.Position ?? -1));
        foreach (var crossing in crossings.All)
            registry.Add(new Variable($"world.crossing.{crossing.Data.Id}.closed", VariableKind.Number, "", () => crossing.Closed));
    }
}
