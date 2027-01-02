using Weltgleis.Core.Network;

namespace Weltgleis.Core.Sound;

/// <summary>A place where wheels hit something.</summary>
/// <param name="Distance">Along the route, in metres.</param>
public readonly record struct Knock(double Distance, KnockKind Kind);

/// <summary>
/// Where the wheels on a route hit something. The map only knows points: where tracks part and where they cross. Where the rails of one
/// track go through those of the other follows from the geometry.
/// </summary>
public static class TrackKnocks
{
    private const double Gauge = 1.435;       // m between the rails
    private const double LongestSwitch = 80;  // m, no turnout is longer than that (estimate)
    private const double Look = 30;           // m, how far from a crossing its angle is measured, because the map rounds what is nearer

    /// <param name="joints">Distances of joints in the rails, which the map does not know.</param>
    public static Knock[] Along(RouteLine line, IEnumerable<double> joints)
    {
        var knocks = joints.Select(d => new Knock(d, KnockKind.Joint)).ToList();
        var (graph, points) = (line.Graph, line.Points);
        for (var i = 1; i < points.Count - 1; i++)
        {
            var at = points[i];
            if (graph.Neighbours(at).Count < 3) continue;
            var distance = line.DistanceOf(i);
            foreach (var other in graph.Neighbours(at))
            {
                if (other == points[i - 1] || other == points[i + 1]) continue;
                // The other track leaves forwards, or it comes in from behind.
                var forwards = Point.Angle(graph[points[i + 1]] - graph[at], graph[other] - graph[at]) < 90;
                if (graph.IsSwitch(at) || graph.Neighbours(at).Count == 3)
                {
                    knocks.Add(new(distance, KnockKind.Blade));
                    if (WhereRailsCross(line, i, other, forwards ? 1 : -1) is { } frog) knocks.Add(new(distance + frog, KnockKind.Frog));
                }
                // Each of the two arms of a track that crosses is seen once; one of them is enough.
                else if (forwards)
                {
                    if (ApartAt(line, i, other, Look) is not { } apart) continue;
                    // Two straight tracks at an angle a are 2 l sin(a / 2) apart after l, and their rails meet g / (2 tan(a / 2)) from the middle.
                    var half = Math.Min(Gauge / 2 / Math.Tan(Math.Asin(Math.Clamp(apart / 2 / Look, 1e-3, 0.99))), LongestSwitch / 2);
                    knocks.AddRange([new(distance - half, KnockKind.Crossing), new(distance, KnockKind.Crossing), new(distance + half, KnockKind.Crossing)]);
                }
            }
        }
        return [.. knocks.OrderBy(k => k.Distance)];
    }

    /// <summary>How far from a switch the inner rails of both tracks cross: where the tracks are one gauge apart.</summary>
    private static double? WhereRailsCross(RouteLine line, int from, int other, int way)
    {
        var (last, before) = (0.0, 0.0);
        foreach (var (along, apart) in Apart(line, from, other, way))
        {
            if (apart >= Gauge) return way * (along - (along - last) * (apart - Gauge) / Math.Max(apart - before, 1e-9));
            (last, before) = (along, apart);
        }
        return null;
    }

    private static double? ApartAt(RouteLine line, int from, int other, double length) =>
        Apart(line, from, other, 1).Where(a => a.Along >= length).Select(a => (double?)(a.Apart * length / a.Along)).FirstOrDefault();

    /// <summary>Follows the route and the track that leaves it, and says at every point how far they have come and how far they are apart.</summary>
    private static IEnumerable<(double Along, double Apart)> Apart(RouteLine line, int from, int other, int way)
    {
        var (graph, points) = (line.Graph, line.Points);
        var (behind, ahead) = (points[from], other);
        var length = (graph[other] - graph[points[from]]).Length;
        for (var i = from + way; i >= 0 && i < points.Count; i += way)
        {
            var along = Math.Abs(line.DistanceOf(i) - line.DistanceOf(from));
            if (along > LongestSwitch) yield break;
            while (length < along)
            {
                if (graph.Continuations(behind, ahead).Cast<int?>().FirstOrDefault() is not { } next) yield break;
                length += (graph[next] - graph[ahead]).Length;
                (behind, ahead) = (ahead, next);
            }
            var (a, b) = (graph[behind], graph[ahead]);
            yield return (along, (a + (b - a) * (1 - (length - along) / Math.Max((b - a).Length, 1e-9)) - graph[points[i]]).Length);
        }
    }
}
