namespace Weltgleis.Core.Network;

/// <summary>A track crossing the line at right angles to another one: how far to the right, and where on which link.</summary>
internal readonly record struct CrossingTrack(double Offset, int A, int B, double Fraction);

/// <summary>Finds the links of a network near a place.</summary>
internal sealed class TrackIndex
{
    private const double Cell = 20;
    private readonly TrackGraph _graph;
    private readonly Dictionary<(int, int), List<(int A, int B)>> _cells = [];

    public TrackIndex(TrackGraph graph)
    {
        _graph = graph;
        for (var a = 0; a < graph.Count; a++)
            foreach (var b in graph.Neighbours(a))
            {
                if (a > b) continue;
                foreach (var cell in new[] { CellOf(graph[a]), CellOf(graph[b]) }.Distinct())
                {
                    if (!_cells.TryGetValue(cell, out var links)) _cells[cell] = links = [];
                    links.Add((a, b));
                }
            }
    }

    public IEnumerable<(int A, int B)> Near(Point at, double radius)
    {
        var (low, high) = (CellOf(at - new Point(radius, radius)), CellOf(at + new Point(radius, radius)));
        var found = new HashSet<(int, int)>();
        for (var x = low.Item1; x <= high.Item1; x++)
            for (var z = low.Item2; z <= high.Item2; z++)
                if (_cells.TryGetValue((x, z), out var links))
                    found.UnionWith(links);
        return found;
    }

    /// <summary>All tracks crossing the line through a point at right angles to the direction there, left to right.</summary>
    public List<CrossingTrack> CrossSection(Point at, Point forward, double reach)
    {
        var right = new Point(-forward.Z, forward.X);
        var hits = new List<CrossingTrack>();
        foreach (var (a, b) in Near(at, reach))
        {
            var (pa, pb) = (_graph[a] - at, _graph[b] - at);
            var (ta, tb) = (pa.X * forward.X + pa.Z * forward.Z, pb.X * forward.X + pb.Z * forward.Z);
            if (ta * tb > 0 || ta == tb) continue;
            var f = ta / (ta - tb);
            var q = pa + (pb - pa) * f;
            var offset = q.X * right.X + q.Z * right.Z;
            if (Math.Abs(offset) <= reach) hits.Add(new(offset, a, b, f));
        }
        return hits.OrderBy(h => h.Offset).ToList();
    }

    private static (int, int) CellOf(Point p) => ((int)Math.Floor(p.X / Cell), (int)Math.Floor(p.Z / Cell));
}
