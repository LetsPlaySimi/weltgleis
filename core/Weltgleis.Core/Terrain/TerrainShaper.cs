using Weltgleis.Core.Network;

namespace Weltgleis.Core.Terrain;

/// <summary>
/// The landscape as it is drawn: the measured ground, raised to an embankment or lowered to a cutting wherever
/// the track runs above or below it. Bridges leave the ground beneath them alone.
/// </summary>
public sealed class TerrainShaper
{
    public const double FormationDepth = 0.65;  // m, the ground under the track lies this far below the rails
    public const double FlatHalfWidth = 6.5;    // m, level ground to each side; hides the coarseness of the mesh
    public const double Slope = 1 / 1.5;        // side slopes of embankments and cuttings
    private const double Reach = 40, Bucket = 50;

    /// <summary>ToBridgeA and ToBridgeB are the distances along the track from each end to the next bridge.</summary>
    private readonly record struct Link(Point A, Point B, double HeightA, double HeightB,
        bool Bridge, bool Tunnel, double ToBridgeA, double ToBridgeB);

    private readonly TerrainGrid _grid;
    private readonly double _originHeight;
    private readonly Dictionary<(int, int), List<Link>> _buckets = [];

    public TerrainShaper(TerrainGrid grid, TrackGraph graph)
    {
        _grid = grid;
        _originHeight = graph.Data.OriginHeight;
        var toBridge = DistancesToBridges(graph);

        for (var a = 0; a < graph.Count; a++)
        {
            foreach (var b in graph.Neighbours(a))
            {
                if (a > b) continue;
                var way = graph.Way(a, b);
                var link = new Link(graph[a], graph[b], graph.Height(a), graph.Height(b),
                    way.Bridge, way.Tunnel, toBridge[a], toBridge[b]);
                var bucket = BucketOf((link.A.X + link.B.X) / 2, (link.A.Z + link.B.Z) / 2);
                if (!_buckets.TryGetValue(bucket, out var list)) _buckets[bucket] = list = [];
                list.Add(link);
            }
        }
    }

    private static double[] DistancesToBridges(TrackGraph graph)
    {
        var distance = new double[graph.Count];
        Array.Fill(distance, double.PositiveInfinity);
        var queue = new PriorityQueue<int, double>();
        for (var i = 0; i < graph.Count; i++)
            if (graph.Neighbours(i).Any(n => graph.Way(i, n).Bridge))
            {
                distance[i] = 0;
                queue.Enqueue(i, 0);
            }
        while (queue.TryDequeue(out var point, out var reached))
        {
            if (reached > distance[point] || reached > Reach) continue;
            foreach (var next in graph.Neighbours(point))
            {
                var through = reached + (graph[next] - graph[point]).Length;
                if (through >= distance[next]) continue;
                distance[next] = through;
                queue.Enqueue(next, through);
            }
        }
        return distance;
    }

    /// <summary>Height of the drawn ground above the scene zero at one place.</summary>
    public double Height(double x, double z) => Heights(x, z, 1, 1, 1)[0];

    /// <summary>Heights of a whole grid of places, row by row. Safe to call from several threads.</summary>
    public float[] Heights(double minX, double minZ, double cell, int columns, int rows)
    {
        var count = columns * rows;
        var lower = new double[count];
        var upper = new double[count];
        Array.Fill(lower, double.NegativeInfinity);
        Array.Fill(upper, double.PositiveInfinity);

        var (maxX, maxZ) = (minX + (columns - 1) * cell, minZ + (rows - 1) * cell);
        var (low, high) = (BucketOf(minX - Reach - 10, minZ - Reach - 10), BucketOf(maxX + Reach + 10, maxZ + Reach + 10));
        for (var bx = low.Item1; bx <= high.Item1; bx++)
            for (var bz = low.Item2; bz <= high.Item2; bz++)
                if (_buckets.TryGetValue((bx, bz), out var links))
                    foreach (var link in links) Apply(link);

        var result = new float[count];
        for (var row = 0; row < rows; row++)
            for (var column = 0; column < columns; column++)
            {
                var i = row * columns + column;
                var ground = _grid.Height(minX + column * cell, minZ + row * cell) - _originHeight;
                // Where two tracks disagree, staying below the lower one keeps it uncovered.
                result[i] = (float)Math.Min(Math.Max(ground, lower[i]), upper[i]);
            }
        return result;

        void Apply(Link link)
        {
            if (link.Tunnel) return;
            var first = (Column: Math.Max(0, (int)Math.Ceiling((Math.Min(link.A.X, link.B.X) - Reach - minX) / cell)),
                Row: Math.Max(0, (int)Math.Ceiling((Math.Min(link.A.Z, link.B.Z) - Reach - minZ) / cell)));
            var last = (Column: Math.Min(columns - 1, (int)Math.Floor((Math.Max(link.A.X, link.B.X) + Reach - minX) / cell)),
                Row: Math.Min(rows - 1, (int)Math.Floor((Math.Max(link.A.Z, link.B.Z) + Reach - minZ) / cell)));
            var direction = link.B - link.A;
            var squared = Math.Max(direction.X * direction.X + direction.Z * direction.Z, 1e-9);

            for (var row = first.Row; row <= last.Row; row++)
                for (var column = first.Column; column <= last.Column; column++)
                {
                    var from = new Point(minX + column * cell, minZ + row * cell) - link.A;
                    var t = (from.X * direction.X + from.Z * direction.Z) / squared;
                    var clamped = Math.Clamp(t, 0, 1);
                    var distance = (from - direction * clamped).Length;
                    if (distance > Reach) continue;
                    var formation = link.HeightA + (link.HeightB - link.HeightA) * clamped - FormationDepth;
                    var side = Math.Max(0, distance - FlatHalfWidth) * Slope;
                    var i = row * columns + column;
                    upper[i] = Math.Min(upper[i], formation + side);
                    // No embankment under a bridge, also not the rounded end of one leading up to it.
                    var length = Math.Sqrt(squared);
                    if (!link.Bridge && -t * length <= link.ToBridgeA && (t - 1) * length <= link.ToBridgeB)
                        lower[i] = Math.Max(lower[i], formation - side);
                }
        }
    }

    private static (int, int) BucketOf(double x, double z) => ((int)Math.Floor(x / Bucket), (int)Math.Floor(z / Bucket));
}
