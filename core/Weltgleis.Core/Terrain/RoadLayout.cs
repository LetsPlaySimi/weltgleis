using Weltgleis.Core.Network;

namespace Weltgleis.Core.Terrain;

/// <summary>A short piece of road on the ground. The edges are given at both ends, so that pieces join in curves.</summary>
public readonly record struct RoadPiece(Point LeftA, Point RightA, Point LeftB, Point RightB, RoadSurface Surface)
{
    public Point Middle => (LeftA + RightB) * 0.5;
}

/// <summary>A cut through the deck of a road bridge.</summary>
public readonly record struct BridgeCut(Point Left, Point Right, double Height);

/// <summary>Cuts roads into pieces that lie on the ground, and gives bridges over the line their height.</summary>
public static class RoadLayout
{
    // Estimates, in metres.
    public const double Step = 4;
    private const double OnTrack = 3.2;     // from the middle of a track, where a level crossing takes over
    private const double Headroom = 7;      // from the rails to the road, enough for an overhead line under the deck
    private const double Ramp = 0.08;       // steepest way up to that height

    /// <summary>The pieces of all roads that are not bridges. They stop at open tracks and go through under railway bridges.</summary>
    public static IEnumerable<RoadPiece> Pieces(IEnumerable<Road> roads, TrackGraph graph)
    {
        var index = new TrackIndex(graph);
        bool Blocked(Point at) => index.Near(at, OnTrack).Any(l => graph.Way(l.A, l.B) is { Tunnel: false, Bridge: false }
            && DistanceTo(at, graph[l.A], graph[l.B]) < OnTrack);
        foreach (var road in roads.Where(r => !r.Bridge))
        {
            var cuts = Cuts(road);
            foreach (var (a, b) in cuts.Zip(cuts.Skip(1)))
                if (!Blocked((a.Left + a.Right + b.Left + b.Right) * 0.25))
                    yield return new(a.Left, a.Right, b.Left, b.Right, road.Surface);
        }
    }

    /// <summary>Bridges for roads: straight from end to end, and higher where a track below needs room.</summary>
    /// <param name="ground">Height of the measured ground in the scene.</param>
    public static IEnumerable<(Road Road, IReadOnlyList<BridgeCut> Cuts)> Bridges(IEnumerable<Road> roads, TrackGraph graph,
        Func<double, double, double> ground)
    {
        var index = new TrackIndex(graph);
        foreach (var road in roads.Where(r => r.Bridge)) yield return (road, Bridge(road, graph, index, ground));
    }

    private static List<BridgeCut> Bridge(Road road, TrackGraph graph, TrackIndex index, Func<double, double, double> ground)
    {
        var cuts = Cuts(road);
        var along = new double[cuts.Count];
        for (var i = 1; i < cuts.Count; i++) along[i] = along[i - 1] + (Middle(cuts[i]) - Middle(cuts[i - 1])).Length;
        double GroundAt(int i) => ground(Middle(cuts[i]).X, Middle(cuts[i]).Z);
        var (start, end, length) = (GroundAt(0), GroundAt(cuts.Count - 1), Math.Max(along[^1], 1e-9));
        var heights = along.Select(s => start + (end - start) * s / length).ToArray();

        var needs = new List<(double Along, double Height)>();
        for (var i = 0; i < cuts.Count; i++)
        {
            var (middle, reach) = (Middle(cuts[i]), (cuts[i].Right - cuts[i].Left).Length / 2 + 2);
            foreach (var (a, b) in index.Near(middle, reach))
                if (!graph.Way(a, b).Tunnel && DistanceTo(middle, graph[a], graph[b]) < reach)
                    needs.Add((along[i], Math.Max(graph.Height(a), graph.Height(b)) + Headroom));
        }
        for (var i = 0; i < heights.Length; i++)
            foreach (var need in needs) heights[i] = Math.Max(heights[i], need.Height - Math.Abs(along[i] - need.Along) * Ramp);
        return cuts.Select((c, i) => new BridgeCut(c.Left, c.Right, heights[i])).ToList();
    }

    private static Point Middle((Point Left, Point Right) cut) => (cut.Left + cut.Right) * 0.5;

    /// <summary>The edges of a road every few metres and at every corner.</summary>
    private static List<(Point Left, Point Right)> Cuts(Road road)
    {
        var points = new List<Point> { road.Course[0] };
        foreach (var next in road.Course.Skip(1))
        {
            var (from, length) = (points[^1], (next - points[^1]).Length);
            if (length < 0.05) continue;
            var steps = (int)Math.Ceiling(length / Step);
            for (var i = 1; i <= steps; i++) points.Add(from + (next - from) * ((double)i / steps));
        }
        if (points.Count < 2) return [];
        return points.Select((p, i) =>
        {
            Point Direction(int a, int b) => points[b] - points[a] is var d ? d * (1 / Math.Max(d.Length, 1e-9)) : default;
            var before = Direction(Math.Max(i - 1, 0), Math.Max(i, 1));
            var after = Direction(Math.Min(i, points.Count - 2), Math.Min(i + 1, points.Count - 1));
            var sum = before + after;
            // In a sharp corner the edge is further out, up to a limit.
            var forward = sum.Length < 0.2 ? after : sum * (1 / sum.Length);
            var stretch = Math.Min(1.5, 1 / Math.Max(0.1, forward.X * after.X + forward.Z * after.Z));
            var right = new Point(-forward.Z, forward.X) * (road.Width / 2 * stretch);
            return (p - right, p + right);
        }).ToList();
    }

    private static double DistanceTo(Point place, Point a, Point b)
    {
        var (from, d) = (place - a, b - a);
        var t = Math.Clamp((from.X * d.X + from.Z * d.Z) / Math.Max(d.X * d.X + d.Z * d.Z, 1e-9), 0, 1);
        return (from - d * t).Length;
    }
}
