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
    private const double BehindWall = 12, BeyondWall = 25; // m on either side of a wall that it shapes
    private const double FinestForWalls = 3;               // m, coarser grids cannot show walls
    private const double Support = 1.8;                    // m from a track where the ground always carries it
    private const double RiverDepth = 1.5;                 // m the bed lies below the measured water level
    private const double TubeHalfWidth = 4.2, TubeHeight = 7.5; // m, the room a tunnel mouth must have
    // Where the measured hill is too thin to hide a tunnel, earth is put over it (m above the rails, m, -).
    private const double CoverHeight = 8, CoverHalfWidth = 6, CoverSlope = 1;
    // Further out than this (m) a cutting turns into a rock face, ever steeper (1/m), so that the measured hill
    // takes over without a step where the track stops shaping it.
    private const double RockFrom = 14, RockSteepening = 0.5;

    private readonly Dictionary<(int, int), List<Link>> _tunnels = [];

    /// <summary>The distances along the track from each end to the next bridge and to the next tunnel portal.</summary>
    private readonly record struct Link(Point A, Point B, double HeightA, double HeightB,
        bool Bridge, bool Tunnel, double ToBridgeA, double ToBridgeB, double ToMouthA, double ToMouthB);

    private readonly record struct WallPiece(Point A, Point B, double LowA, double LowB, double HighA, double HighB,
        bool Cut);

    private readonly Dictionary<(int, int), List<WallPiece>> _walls = [];
    private readonly TerrainGrid _grid;
    private readonly double _originHeight;
    private readonly Dictionary<(int, int), List<Link>> _buckets = [];

    public TerrainShaper(TerrainGrid grid, TrackGraph graph)
    {
        _grid = grid;
        _originHeight = graph.Data.OriginHeight;
        var toBridge = DistancesTo(graph, i => graph.Neighbours(i).Any(n => graph.Way(i, n).Bridge));
        var toMouth = DistancesTo(graph, i => graph.Neighbours(i).Any(n => graph.Way(i, n).Tunnel)
            && graph.Neighbours(i).Any(n => !graph.Way(i, n).Tunnel));

        for (var a = 0; a < graph.Count; a++)
        {
            foreach (var b in graph.Neighbours(a))
            {
                if (a > b) continue;
                var way = graph.Way(a, b);
                var link = new Link(graph[a], graph[b], graph.Height(a), graph.Height(b),
                    way.Bridge, way.Tunnel, toBridge[a], toBridge[b], toMouth[a], toMouth[b]);
                var bucket = BucketOf((link.A.X + link.B.X) / 2, (link.A.Z + link.B.Z) / 2);
                if (!_buckets.TryGetValue(bucket, out var list)) _buckets[bucket] = list = [];
                list.Add(link);
                if (!way.Tunnel) continue;
                if (!_tunnels.TryGetValue(bucket, out var tunnels)) _tunnels[bucket] = tunnels = [];
                tunnels.Add(link);
            }
        }

        foreach (var wall in graph.Data.Walls ?? [])
            foreach (var (p, q) in wall.Points.Zip(wall.Points.Skip(1)))
            {
                var piece = new WallPiece(new(p[0], p[1]), new(q[0], q[1]), p[2] - _originHeight, q[2] - _originHeight,
                    p[3] - _originHeight, q[3] - _originHeight, wall.Cut);
                var bucket = BucketOf((piece.A.X + piece.B.X) / 2, (piece.A.Z + piece.B.Z) / 2);
                if (!_walls.TryGetValue(bucket, out var list)) _walls[bucket] = list = [];
                list.Add(piece);
            }
    }

    /// <summary>For every point, how far along the track the next one with the property is.</summary>
    private static double[] DistancesTo(TrackGraph graph, Func<int, bool> property)
    {
        var distance = new double[graph.Count];
        Array.Fill(distance, double.PositiveInfinity);
        var queue = new PriorityQueue<int, double>();
        for (var i = 0; i < graph.Count; i++)
            if (property(i))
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

    public bool HasTunnels => _tunnels.Count > 0;

    /// <summary>The height of the water at a place, or null on land.</summary>
    public double? WaterLevel(double x, double z) => _grid.WaterLevel(x, z) - _originHeight;

    /// <summary>
    /// Whether drawn ground at this point would stand inside a tunnel. The ground there is left open; the hill
    /// high above the tunnel stays.
    /// </summary>
    public bool InTunnelMouth(double x, double z, double height)
    {
        var place = new Point(x, z);
        var (column, row) = BucketOf(x, z);
        for (var dx = -1; dx <= 1; dx++)
            for (var dz = -1; dz <= 1; dz++)
            {
                if (!_tunnels.TryGetValue((column + dx, row + dz), out var links)) continue;
                foreach (var link in links)
                {
                    var (from, direction) = (place - link.A, link.B - link.A);
                    var t = Math.Clamp((from.X * direction.X + from.Z * direction.Z)
                        / Math.Max(direction.X * direction.X + direction.Z * direction.Z, 1e-9), 0, 1);
                    var rail = link.HeightA + (link.HeightB - link.HeightA) * t;
                    if ((from - direction * t).Length <= TubeHalfWidth && height > rail - 0.5 && height < rail + TubeHeight)
                        return true;
                }
            }
        return false;
    }

    /// <summary>Whether there is any tunnel close to a square of this size.</summary>
    public bool TunnelNear(double minX, double minZ, double size)
    {
        var (low, high) = (BucketOf(minX - Bucket, minZ - Bucket), BucketOf(minX + size + Bucket, minZ + size + Bucket));
        return _tunnels.Keys.Any(k => k.Item1 >= low.Item1 && k.Item1 <= high.Item1 && k.Item2 >= low.Item2 && k.Item2 <= high.Item2);
    }

    /// <summary>
    /// Whether a triangle of drawn ground reaches into a tunnel and has to be left out. Its corners, the middles
    /// of its sides and its centre are looked at: a triangle can cross a portal with all corners outside.
    /// </summary>
    public bool BlocksTunnel((double X, double Z, double Height) a, (double X, double Z, double Height) b,
        (double X, double Z, double Height) c)
    {
        bool Inside(double wa, double wb, double wc) => InTunnelMouth(a.X * wa + b.X * wb + c.X * wc,
            a.Z * wa + b.Z * wb + c.Z * wc, a.Height * wa + b.Height * wb + c.Height * wc);
        const double third = 1.0 / 3;
        return Inside(1, 0, 0) || Inside(0, 1, 0) || Inside(0, 0, 1) || Inside(0.5, 0.5, 0) || Inside(0, 0.5, 0.5)
            || Inside(0.5, 0, 0.5) || Inside(third, third, third);
    }

    /// <summary>The ground before the line was built: under water the bed, not the surface.</summary>
    private double Natural(double x, double z) => Ground(x, z) - RiverDepth * _grid.Wetness(x, z);

    /// <summary>Height of the measured ground above the scene zero.</summary>
    public double Ground(double x, double z) => _grid.Height(x, z) - _originHeight;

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
        var support = new double[count];
        Array.Fill(support, double.NegativeInfinity);
        // Earth over tunnels, and how high it may get without burying an open track beside it.
        var cover = new double[count];
        Array.Fill(cover, double.NegativeInfinity);
        var beside = new double[count];
        Array.Fill(beside, double.PositiveInfinity);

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
                var ground = Natural(minX + column * cell, minZ + row * cell);
                // Where two tracks disagree, staying below the lower one keeps it uncovered.
                var shaped = Math.Min(Math.Max(ground, lower[i]), upper[i]);
                result[i] = (float)Math.Max(shaped, Math.Min(cover[i], beside[i]));
            }
        if (cell <= FinestForWalls) ApplyWalls(result, support, upper, minX, minZ, cell, columns, rows);
        return result;

        void Apply(Link link)
        {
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
                    // The rounded end of a piece of track must not reach past a portal: the earth over a tunnel
                    // stops there, and so does the cutting in front of it.
                    var length = Math.Sqrt(squared);
                    var shortOfMouth = -t * length <= link.ToMouthA + 0.01 && (t - 1) * length <= link.ToMouthB + 0.01;
                    if (link.Tunnel)
                    {
                        if (shortOfMouth)
                            cover[i] = Math.Max(cover[i], formation + FormationDepth + CoverHeight
                                - Math.Max(0, distance - CoverHalfWidth) * CoverSlope);
                        continue;
                    }
                    if (shortOfMouth) beside[i] = Math.Min(beside[i], formation + side);
                    var rock = Math.Max(0, distance - RockFrom);
                    upper[i] = Math.Min(upper[i], formation + side + rock * rock * RockSteepening);
                    // No embankment under a bridge, also not the rounded end of one leading up to it.
                    if (!link.Bridge && -t * length <= link.ToBridgeA && (t - 1) * length <= link.ToBridgeB)
                    {
                        lower[i] = Math.Max(lower[i], formation - side);
                        if (distance <= Support) support[i] = Math.Max(support[i], formation);
                    }
                }
        }
    }

    /// <summary>
    /// Next to a retaining wall the ground is not a bank but a step. The step in the mesh is one cell wide, so
    /// it is put behind the wall, where the wall and its top hide it.
    /// </summary>
    private void ApplyWalls(float[] result, double[] support, double[] upper, double minX, double minZ, double cell,
        int columns, int rows)
    {
        var nearest = new double[result.Length];
        Array.Fill(nearest, double.PositiveInfinity);
        var found = new (double Outward, double Low, double High, bool Cut)[result.Length];

        var (maxX, maxZ) = (minX + (columns - 1) * cell, minZ + (rows - 1) * cell);
        var (low, high) = (BucketOf(minX - Bucket, minZ - Bucket), BucketOf(maxX + Bucket, maxZ + Bucket));
        for (var bx = low.Item1; bx <= high.Item1; bx++)
            for (var bz = low.Item2; bz <= high.Item2; bz++)
                if (_walls.TryGetValue((bx, bz), out var pieces))
                    foreach (var piece in pieces) Stamp(piece);

        var margin = cell * Math.Sqrt(2);
        for (var i = 0; i < result.Length; i++)
        {
            if (double.IsPositiveInfinity(nearest[i])) continue;
            var (outward, foot, top, cut) = found[i];
            var ground = Natural(minX + i % columns * cell, minZ + i / columns * cell);
            double value = result[i];
            if (cut)
            {
                if (outward > margin) value = outward < 6 ? Math.Max(ground, top) : ground;
                else if (outward >= -BehindWall) value = Math.Min(value, foot);
            }
            else
            {
                if (outward > -margin)
                    value = Math.Min(Math.Max(outward < 6 ? Math.Min(ground, foot) : ground, support[i]), upper[i]);
                else if (outward >= -BehindWall) value = Math.Min(Math.Max(value, top), upper[i]);
            }
            result[i] = (float)value;
        }

        void Stamp(WallPiece piece)
        {
            var direction = piece.B - piece.A;
            var length = Math.Max(direction.Length, 1e-9);
            var firstColumn = Math.Max(0, (int)Math.Ceiling((Math.Min(piece.A.X, piece.B.X) - BeyondWall - minX) / cell));
            var firstRow = Math.Max(0, (int)Math.Ceiling((Math.Min(piece.A.Z, piece.B.Z) - BeyondWall - minZ) / cell));
            var lastColumn = Math.Min(columns - 1, (int)Math.Floor((Math.Max(piece.A.X, piece.B.X) + BeyondWall - minX) / cell));
            var lastRow = Math.Min(rows - 1, (int)Math.Floor((Math.Max(piece.A.Z, piece.B.Z) + BeyondWall - minZ) / cell));
            for (var row = firstRow; row <= lastRow; row++)
                for (var column = firstColumn; column <= lastColumn; column++)
                {
                    var from = new Point(minX + column * cell, minZ + row * cell) - piece.A;
                    var t = (from.X * direction.X + from.Z * direction.Z) / (length * length);
                    if (t is < -0.05 or > 1.05) continue;
                    // Positive on the right of the wall, away from the track.
                    var outward = (from.Z * direction.X - from.X * direction.Z) / length;
                    var i = row * columns + column;
                    if (Math.Abs(outward) > BeyondWall || Math.Abs(outward) >= nearest[i]) continue;
                    nearest[i] = Math.Abs(outward);
                    var share = Math.Clamp(t, 0, 1);
                    found[i] = (outward, piece.LowA + (piece.LowB - piece.LowA) * share,
                        piece.HighA + (piece.HighB - piece.HighA) * share, piece.Cut);
                }
        }
    }

    private static (int, int) BucketOf(double x, double z) => ((int)Math.Floor(x / Bucket), (int)Math.Floor(z / Bucket));
}
