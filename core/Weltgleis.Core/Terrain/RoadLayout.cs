using Weltgleis.Core.Network;

namespace Weltgleis.Core.Terrain;

/// <summary>
/// A short piece of road. The edges are given at both ends, so that pieces join in curves. The heights are those of the
/// road on its way up or down to a bridge, and not a number where it simply lies on the ground.
/// </summary>
public readonly record struct RoadPiece(Point LeftA, Point RightA, Point LeftB, Point RightB, RoadSurface Surface,
    double HeightA = double.NaN, double HeightB = double.NaN)
{
    public Point Middle => (LeftA + RightB) * 0.5;
    public bool IsRamp => !double.IsNaN(HeightA);
}

/// <summary>A cut through the deck of a road bridge.</summary>
public readonly record struct BridgeCut(Point Left, Point Right, double Height)
{
    public Point Middle => (Left + Right) * 0.5;
}

/// <summary>
/// Cuts roads into pieces and gives bridges their height. Terrain models show the ground without bridges and often
/// without the ends of their ramps, so the roads that lead to a bridge are taken up or down to it.
/// </summary>
public sealed class RoadLayout
{
    // Estimates, in metres.
    public const double Step = 4;
    private const double OnTrack = 3.2;     // from the middle of a track, where a level crossing takes over
    private const double Headroom = 7;      // from the rails to the road, enough for an overhead line under the deck
    private const double RoadRamp = 0.08, PathRamp = 0.35; // steepest way to a bridge; paths often have stairs
    private const double HighestRamp = 12;  // m up or down, further away a bridge changes nothing
    private const double BehindEnd = 4;     // m of rise or fall within which the ground shows how high a bridge ends

    private readonly TrackGraph _graph;
    private readonly TrackIndex _index;
    private readonly Func<double, double, double> _drawn, _measured;
    // The roads on the ground as a network of points, to follow them away from a bridge. The effort of a link is how far
    // a ramp may rise on it.
    private readonly Dictionary<(long, long), List<(Point To, double Effort)>> _links = [];
    private readonly Dictionary<(long, long), double> _heights = [];

    /// <param name="drawn">Height of the ground as the game shapes it. Without it there are no ramps.</param>
    /// <param name="measured">Height of the ground before the earthworks of the line.</param>
    public RoadLayout(IReadOnlyList<Road> roads, TrackGraph graph, Func<double, double, double>? drawn = null,
        Func<double, double, double>? measured = null)
    {
        (_graph, _index) = (graph, new TrackIndex(graph));
        (_drawn, _measured) = (drawn ?? ((_, _) => 0), measured ?? drawn ?? ((_, _) => 0));
        var onGround = roads.Where(r => !r.Bridge).Select(r => (Road: r, Points: Points(r))).Where(r => r.Points.Count > 1).ToList();
        foreach (var (road, points) in onGround)
            foreach (var (a, b) in points.Zip(points.Skip(1)))
            {
                var effort = (b - a).Length * Ramp(road.Surface);
                Link(a, b, effort);
                Link(b, a, effort);
            }

        Bridges = roads.Where(r => r.Bridge).Select(r => (r, Bridge(r))).Where(b => b.Item2.Count > 1).ToList();
        if (drawn is not null) BuildRamps();
        Pieces = onGround.SelectMany(r => Cut(r.Road, r.Points)).ToList();
    }

    /// <summary>All roads that are not bridges. They stop at open tracks and go through under railway bridges.</summary>
    public IReadOnlyList<RoadPiece> Pieces { get; }

    /// <summary>
    /// Bridges run straight from end to end, and higher where a track below needs room.
    /// </summary>
    public IReadOnlyList<(Road Road, IReadOnlyList<BridgeCut> Cuts)> Bridges { get; }

    /// <summary>Whether a place is on a track that is neither in a tunnel nor on a bridge.</summary>
    public bool IsOnTrack(Point at) => _index.Near(at, OnTrack).Any(l => _graph.Way(l.A, l.B) is { Tunnel: false, Bridge: false }
        && DistanceTo(at, _graph[l.A], _graph[l.B]) < OnTrack);

    private static double Ramp(RoadSurface surface) => surface == RoadSurface.Path ? PathRamp : RoadRamp;

    private IEnumerable<RoadPiece> Cut(Road road, List<Point> points)
    {
        var cuts = Edges(points, road.Width);
        for (var i = 0; i + 1 < cuts.Count; i++)
        {
            var (a, b) = (cuts[i], cuts[i + 1]);
            if (IsOnTrack((points[i] + points[i + 1]) * 0.5)) continue;
            var piece = new RoadPiece(a.Left, a.Right, b.Left, b.Right, road.Surface);
            var (first, second) = (_heights.TryGetValue(Key(points[i]), out var h), _heights.TryGetValue(Key(points[i + 1]), out var k));
            yield return !first && !second ? piece : piece with
            {
                HeightA = first ? h : _drawn(points[i].X, points[i].Z),
                HeightB = second ? k : _drawn(points[i + 1].X, points[i + 1].Z),
            };
        }
    }

    // ---- Bridges

    private IReadOnlyList<BridgeCut> Bridge(Road road)
    {
        var points = Points(road);
        if (points.Count < 2) return [];
        var cuts = Edges(points, road.Width);
        var along = new double[points.Count];
        for (var i = 1; i < points.Count; i++) along[i] = along[i - 1] + (points[i] - points[i - 1]).Length;
        var (start, end) = (EndHeight(points[0]), EndHeight(points[^1]));
        var heights = along.Select(s => start + (end - start) * s / along[^1]).ToArray();

        var needs = new List<(double Along, double Height)>();
        var reach = road.Width / 2 + 2;
        for (var i = 0; i < points.Count; i++)
            foreach (var (a, b) in _index.Near(points[i], reach))
                if (!_graph.Way(a, b).Tunnel && DistanceTo(points[i], _graph[a], _graph[b]) < reach)
                    needs.Add((along[i], Math.Max(_graph.Height(a), _graph.Height(b)) + Headroom));
        for (var i = 0; i < heights.Length; i++)
            foreach (var need in needs) heights[i] = Math.Max(heights[i], need.Height - Math.Abs(along[i] - need.Along) * Ramp(road.Surface));
        return cuts.Select((c, i) => new BridgeCut(c.Left, c.Right, heights[i])).ToList();
    }

    /// <summary>
    /// How high a bridge ends. Right there the ground may already fall away towards the track, so the road behind it
    /// counts as well, as far as a ramp could come down from there.
    /// </summary>
    private double EndHeight(Point end)
    {
        double Ground(Point p) => Math.Max(_drawn(p.X, p.Z), _measured(p.X, p.Z));
        return Follow([(end, 0)], BehindEnd).Max(p => Ground(p.Place) - p.Effort);
    }

    /// <summary>Keeps the roads behind each bridge within what a ramp from its end can reach.</summary>
    private void BuildRamps()
    {
        var ends = Bridges.SelectMany(b => new[] { b.Cuts[0], b.Cuts[^1] }).Where(c => _links.ContainsKey(Key(c.Middle))).ToList();
        if (ends.Count == 0) return;
        // The highest ramp down from any bridge, and the lowest one up. Searching from the highest end first, the effort
        // of the others starts with how much lower they are.
        var (highest, lowest) = (ends.Max(e => e.Height), ends.Min(e => e.Height));
        var least = Limits(ends.Select(e => (e.Middle, highest - e.Height, e.Height)), (h, effort) => h - effort);
        var most = Limits(ends.Select(e => (e.Middle, e.Height - lowest, e.Height)), (h, effort) => h + effort);
        foreach (var end in ends) _heights[Key(end.Middle)] = end.Height;
        var inTheAir = new List<((long, long) Key, double Low, double High)>();
        foreach (var (key, (place, low)) in least)
        {
            if (_heights.ContainsKey(key)) continue;
            var high = most.TryGetValue(key, out var m) ? m.Height : double.PositiveInfinity;
            var ground = _drawn(place.X, place.Z);
            if (ground >= low && ground <= high) continue;
            // Two bridges can be too close to each other for a ramp.
            if (low > high) _heights[key] = (low + high) / 2;
            else
            {
                _heights[key] = Math.Clamp(ground, low, high);
                if (_links[key].Count > 1) inTheAir.Add((key, low, high));
            }
        }
        Straighten(inTheAir);

        Dictionary<(long, long), (Point Place, double Height)> Limits(IEnumerable<(Point, double Behind, double Height)> from,
            Func<double, double, double> after)
        {
            var result = new Dictionary<(long, long), (Point, double)>();
            var queue = new PriorityQueue<(Point Place, double Height, double Effort), double>();
            foreach (var (place, behind, height) in from) queue.Enqueue((place, height, 0), behind);
            while (queue.TryDequeue(out var at, out var total))
            {
                if (!result.TryAdd(Key(at.Place), (at.Place, after(at.Height, at.Effort)))) continue;
                foreach (var (to, effort) in _links[Key(at.Place)])
                    if (at.Effort + effort <= HighestRamp && !result.ContainsKey(Key(to)))
                        queue.Enqueue((to, at.Height, at.Effort + effort), total + effort);
            }
            return result;
        }
    }

    /// <summary>
    /// Takes ramps straight from the bridge to where the road is on the ground again, without a dip in between. Each
    /// point ends up at the average of its neighbours or at the limit of what a ramp can reach, which is found by
    /// repeated approximation.
    /// </summary>
    private void Straighten(List<((long, long) Key, double Low, double High)> points)
    {
        const int rounds = 400;
        const double overshoot = 1.9; // successive over-relaxation, faster than plain averages
        var numbers = points.Select((p, i) => (p.Key, i)).ToDictionary(p => p.Key, p => p.i);
        var heights = points.Select(p => _heights[p.Key]).ToArray();
        var neighbours = points.Select(p => _links[p.Key].Select(l =>
        {
            var number = numbers.GetValueOrDefault(Key(l.To), -1);
            var height = number >= 0 ? 0 : _heights.TryGetValue(Key(l.To), out var h) ? h : _drawn(l.To.X, l.To.Z);
            return (Number: number, Height: height, Weight: 1 / Math.Max(l.Effort, 1e-3));
        }).ToArray()).ToArray();
        for (var round = 0; round < rounds; round++)
            for (var i = 0; i < heights.Length; i++)
            {
                var (sum, weights) = (0.0, 0.0);
                foreach (var (number, height, weight) in neighbours[i])
                {
                    sum += (number >= 0 ? heights[number] : height) * weight;
                    weights += weight;
                }
                heights[i] = Math.Clamp(heights[i] + (sum / weights - heights[i]) * overshoot, points[i].Low, points[i].High);
            }
        for (var i = 0; i < heights.Length; i++) _heights[points[i].Key] = heights[i];
    }

    // ---- The network of roads

    /// <summary>All points of roads on the ground that can be reached from some places within an effort.</summary>
    private IEnumerable<(Point Place, double Effort)> Follow(IEnumerable<(Point Place, double Effort)> from, double limit)
    {
        var seen = new HashSet<(long, long)>();
        var queue = new PriorityQueue<Point, double>(from.Select(f => (f.Place, f.Effort)));
        while (queue.TryDequeue(out var at, out var effort))
        {
            if (!seen.Add(Key(at))) continue;
            yield return (at, effort);
            foreach (var (to, more) in _links.GetValueOrDefault(Key(at)) ?? [])
                if (effort + more <= limit) queue.Enqueue(to, effort + more);
        }
    }

    private void Link(Point from, Point to, double effort)
    {
        if (!_links.TryGetValue(Key(from), out var list)) _links[Key(from)] = list = [];
        list.Add((to, effort));
    }

    /// <summary>Roads meet in the same point of the map, which files keep to a decimetre.</summary>
    private static (long, long) Key(Point p) => ((long)Math.Round(p.X * 10), (long)Math.Round(p.Z * 10));

    // ---- Geometry

    /// <summary>The middle of a road every few metres and at every corner.</summary>
    private static List<Point> Points(Road road)
    {
        var points = new List<Point> { road.Course[0] };
        foreach (var next in road.Course.Skip(1))
        {
            var (from, length) = (points[^1], (next - points[^1]).Length);
            if (length < 0.05) continue;
            var steps = (int)Math.Ceiling(length / Step);
            for (var i = 1; i < steps; i++) points.Add(from + (next - from) * ((double)i / steps));
            points.Add(next);
        }
        return points;
    }

    private static List<(Point Left, Point Right)> Edges(List<Point> points, double width) => points.Select((p, i) =>
    {
        Point Direction(int a, int b) => points[b] - points[a] is var d ? d * (1 / Math.Max(d.Length, 1e-9)) : default;
        var before = Direction(Math.Max(i - 1, 0), Math.Max(i, 1));
        var after = Direction(Math.Min(i, points.Count - 2), Math.Min(i + 1, points.Count - 1));
        var sum = before + after;
        // In a sharp corner the edge is further out, up to a limit.
        var forward = sum.Length < 0.2 ? after : sum * (1 / sum.Length);
        var stretch = Math.Min(1.5, 1 / Math.Max(0.1, forward.X * after.X + forward.Z * after.Z));
        var right = new Point(-forward.Z, forward.X) * (width / 2 * stretch);
        return (p - right, p + right);
    }).ToList();

    private static double DistanceTo(Point place, Point a, Point b)
    {
        var (from, d) = (place - a, b - a);
        var t = Math.Clamp((from.X * d.X + from.Z * d.Z) / Math.Max(d.X * d.X + d.Z * d.Z, 1e-9), 0, 1);
        return (from - d * t).Length;
    }
}
