using Weltgleis.Core.Looks;
using Weltgleis.Core.Network;

namespace Weltgleis.Core.Terrain;

public enum PlantKind { Broadleaf, Conifer, Bush }

/// <summary>A tree or bush. Height in metres, turn in radians, shade from 0 to 1 to tell neighbours apart.</summary>
/// <param name="Rank">From 0 to 1. If there shall be fewer plants, those with the highest go first.</param>
public readonly record struct Plant(double X, double Z, PlantKind Kind, double Height, double Turn, double Shade, double Rank = 0);

/// <summary>
/// Decides where the trees of a wood or park stand, and which buildings can stay beside the track. The same place
/// on the globe always gives the same answer, on every route, and tiles can be made in any order. Safe to use from several threads.
/// </summary>
public sealed class Planting
{
    // All numbers here are estimates that only matter for the looks.
    public const double TrackClearance = 8;       // m from the middle of a track without trees
    private const double GrassClearance = 3.3;     // m from the middle of a track, where the ballast ends
    private const double BuildingClearance = 2.2; // m from the middle of a track to a wall
    private const double RoadClearance = 2;       // m from the edge of a road at a level crossing
    private const double AtWalls = 1.5;           // m between a trunk and a building
    private const double Spacing = 7;             // m between the places where something may grow
    private const double Bucket = 50;
    private const double EarthworksReach = TerrainShaper.FlatHalfWidth + 1; // m from a track that roads do not change

    private readonly Scenery _scenery;
    private readonly GeoFrame _frame;
    private readonly Dictionary<(int, int), List<Point>> _track = [];
    private readonly Dictionary<(int, int), List<Building>> _buildings = [];
    private readonly Dictionary<(int, int), List<Point>> _trees = [];
    // Places on roads and platforms, and how far around each nothing grows.
    private readonly Dictionary<(int, int), List<(Point At, double Reach)>> _roads = [];
    private readonly Dictionary<(int, int), List<RoadPiece>> _pieces = [];
    private readonly Dictionary<(int, int), List<(Point At, double Radius)>> _treeless = [];

    /// <param name="roads">The roads of the scenery, if they are laid out already.</param>
    public Planting(Scenery scenery, TrackGraph graph, RoadLayout? roads = null)
    {
        (_scenery, _frame) = (scenery, GeoFrame.Of(graph.Data));
        for (var i = 0; i < graph.Count; i++)
            if (graph.Neighbours(i).Any(n => !graph.Way(i, n).Tunnel)) Add(_track, graph[i], graph[i]);

        foreach (var crossing in graph.Data.Crossings ?? [])
            foreach (var (from, to) in crossing.Road.Zip(crossing.Road.Skip(1)))
            {
                var (a, b) = (new Point(from[0], from[1]), new Point(to[0], to[1]));
                var steps = (int)Math.Ceiling((b - a).Length / 2) + 1;
                for (var i = 0; i <= steps; i++) KeepFree(a + (b - a) * ((double)i / steps), crossing.Width);
            }
        foreach (var piece in (roads ?? new RoadLayout(scenery.Roads, graph)).Pieces)
        {
            Add(_pieces, piece.Middle, piece);
            KeepFree(piece.Middle, (piece.RightA - piece.LeftA).Length);
        }
        foreach (var platform in scenery.Platforms)
            foreach (var (left, right) in platform.Left.Zip(platform.Right)) KeepFree((left + right) * 0.5, (right - left).Length + 2);
        void KeepFree(Point at, double width) => Add(_roads, at, (at, Math.Min(width / 2 + RoadClearance, 20)));

        // A large circle is entered in every bucket that it touches, so that a tree only has to look into its own.
        foreach (var circle in scenery.Treeless)
        {
            var (low, high) = (BucketOf(circle.At.X - circle.Radius, circle.At.Z - circle.Radius), BucketOf(circle.At.X + circle.Radius, circle.At.Z + circle.Radius));
            for (var x = low.Item1; x <= high.Item1; x++)
                for (var z = low.Item2; z <= high.Item2; z++) Add(_treeless, new((x + 0.5) * Bucket, (z + 0.5) * Bucket), circle);
        }
        foreach (var building in scenery.Buildings)
            if (!StandsOnTrack(building)) Add(_buildings, new(building.X, building.Z), building);
        foreach (var tree in scenery.Trees) Add(_trees, tree, tree);
    }

    /// <summary>The land cover at a place.</summary>
    public LandCover CoverAt(double x, double z) => _scenery.CoverAt(x, z);

    /// <summary>All buildings with their middle in a square.</summary>
    public IEnumerable<Building> Buildings(double minX, double minZ, double size) =>
        Within(_buildings, minX, minZ, size).Where(b => Inside(b.X, b.Z, minX, minZ, size));

    /// <summary>All pieces of road with their middle in a square.</summary>
    public IEnumerable<RoadPiece> Roads(double minX, double minZ, double size) =>
        Within(_pieces, minX, minZ, size).Where(r => Inside(r.Middle.X, r.Middle.Z, minX, minZ, size));

    /// <summary>
    /// Makes the ground under roads level from side to side, so that it does not show through them. Ramps to bridges get
    /// a bank or a cutting. Close to the tracks the earthworks of the line stay as they are.
    /// </summary>
    /// <param name="heights">A grid of heights, row by row, which is changed.</param>
    /// <param name="ground">The height at any place before the change, also outside the grid.</param>
    public void LevelRoads(float[] heights, double minX, double minZ, double cell, int columns, int rows, Func<double, double, double> ground)
    {
        var margin = cell * 1.5; // all corners of a triangle under the road have to be level
        var size = (Math.Max(columns, rows) - 1) * cell;
        var nearest = new double[heights.Length];
        Array.Fill(nearest, double.PositiveInfinity);
        // How high banks beside a ramp keep the ground, and how low cuttings.
        var (banks, cuttings) = (new double[heights.Length], new double[heights.Length]);
        Array.Fill(banks, double.NegativeInfinity);
        Array.Fill(cuttings, double.PositiveInfinity);
        const double reach = 40, bankReach = 18;
        foreach (var piece in Within(_pieces, minX - reach, minZ - reach, size + 2 * reach))
        {
            var (a, b) = ((piece.LeftA + piece.RightA) * 0.5, (piece.LeftB + piece.RightB) * 0.5);
            var level = Math.Max((piece.RightA - piece.LeftA).Length, (piece.RightB - piece.LeftB).Length) / 2 + margin;
            var half = piece.IsRamp ? level + bankReach : level;
            if (Math.Max(a.X, b.X) < minX - half || Math.Min(a.X, b.X) > minX + size + half
                || Math.Max(a.Z, b.Z) < minZ - half || Math.Min(a.Z, b.Z) > minZ + size + half) continue;
            var (d, groundA, groundB) = (b - a, ground(a.X, a.Z), ground(b.X, b.Z));
            var (heightA, heightB) = piece.IsRamp ? (piece.HeightA, piece.HeightB) : (groundA, groundB);
            var above = heightA + heightB > groundA + groundB;
            var squared = Math.Max(d.X * d.X + d.Z * d.Z, 1e-9);
            var (firstColumn, lastColumn) = (Math.Max(0, (int)Math.Ceiling((Math.Min(a.X, b.X) - half - minX) / cell)),
                Math.Min(columns - 1, (int)Math.Floor((Math.Max(a.X, b.X) + half - minX) / cell)));
            var (firstRow, lastRow) = (Math.Max(0, (int)Math.Ceiling((Math.Min(a.Z, b.Z) - half - minZ) / cell)),
                Math.Min(rows - 1, (int)Math.Floor((Math.Max(a.Z, b.Z) + half - minZ) / cell)));
            for (var row = firstRow; row <= lastRow; row++)
                for (var column = firstColumn; column <= lastColumn; column++)
                {
                    var from = new Point(minX + column * cell, minZ + row * cell) - a;
                    var t = Math.Clamp((from.X * d.X + from.Z * d.Z) / squared, 0, 1);
                    var distance = (from - d * t).Length;
                    var i = row * columns + column;
                    if (distance > half || distance > level && !piece.IsRamp || distance >= nearest[i] && distance <= level) continue;
                    var place = a + from;
                    if (Around(_track, place, EarthworksReach).Any(p => (p - place).Length < EarthworksReach)) continue;
                    var height = heightA + (heightB - heightA) * t;
                    if (distance <= level)
                    {
                        nearest[i] = distance;
                        heights[i] = (float)height;
                    }
                    else if (above) banks[i] = Math.Max(banks[i], height - (distance - level) * TerrainShaper.Slope);
                    else cuttings[i] = Math.Min(cuttings[i], height + (distance - level) * TerrainShaper.Slope);
                }
        }
        for (var i = 0; i < heights.Length; i++)
            if (double.IsPositiveInfinity(nearest[i])) heights[i] = (float)Math.Min(Math.Max(heights[i], banks[i]), cuttings[i]);
    }

    /// <summary>All trees and bushes in a square, without a look at the water.</summary>
    public IEnumerable<Plant> Plants(double minX, double minZ, double size)
    {
        foreach (var tree in Within(_trees, minX, minZ, size))
        {
            if (!Inside(tree.X, tree.Z, minX, minZ, size) || !IsFree(tree, single: true)) continue;
            var place = _frame.At(tree);
            yield return Grow(tree, PlantKind.Broadleaf, 8, 15, place.Value);
        }

        // The grid lies on the globe and not on the route, which has its origin anywhere.
        var corners = new Point[] { new(minX, minZ), new(minX + size, minZ), new(minX, minZ + size), new(minX + size, minZ + size) }.Select(_frame.Surface).ToList();
        var (firstColumn, lastColumn) = ((int)Math.Floor(corners.Min(c => c.East) / Spacing) - 1, (int)Math.Floor(corners.Max(c => c.East) / Spacing) + 1);
        var (firstRow, lastRow) = ((int)Math.Floor(corners.Min(c => c.North) / Spacing) - 1, (int)Math.Floor(corners.Max(c => c.North) / Spacing) + 1);
        for (var column = firstColumn; column <= lastColumn; column++)
            for (var row = firstRow; row <= lastRow; row++)
            {
                Point At(double alongColumn, double alongRow) => _frame.FromSurface((column + alongColumn) * Spacing, (row + alongRow) * Spacing);
                var middle = At(0.5, 0.5);
                var cover = CoverAt(middle.X, middle.Z);
                if (Choose(cover, Random(column, row, 0), Random(column, row, 1)) is not var (kind, low, high)) continue;
                // Orchards are planted in rows, everything else stands at random.
                var spread = cover == LandCover.Orchard ? 0 : 0.9;
                var place = At(0.5 + (Random(column, row, 2) - 0.5) * spread, 0.5 + (Random(column, row, 3) - 0.5) * spread);
                var (c, r) = (column, row);
                if (Inside(place.X, place.Z, minX, minZ, size) && IsFree(place, single: false))
                    yield return Grow(place, kind, low, high, purpose => Random(c, r, purpose));
            }
    }

    /// <summary>What grows at one place, if anything: the kind and the range of its height.</summary>
    /// <param name="chance">From 0 to 1, whether something grows.</param>
    /// <param name="which">From 0 to 1, what it is.</param>
    private static (PlantKind Kind, double Low, double High)? Choose(LandCover cover, double chance, double which)
    {
        (PlantKind, double, double)? Some(double share, double bushes, double conifers, double low, double high) =>
            chance >= share ? null
            : which < bushes ? (PlantKind.Bush, 1.2, 3)
            : (which < bushes + conifers ? PlantKind.Conifer : PlantKind.Broadleaf, low, high);
        return cover switch
        {
            LandCover.BroadleafForest => Some(0.85, 0.08, 0.02, 13, 23),
            LandCover.ConiferForest => Some(0.9, 0.03, 0.9, 13, 25),
            LandCover.MixedForest => Some(0.85, 0.06, 0.4, 13, 24),
            LandCover.Scrub => Some(0.6, 0.85, 0, 4, 8),
            LandCover.Heath => Some(0.12, 0.9, 0.05, 3, 7),
            LandCover.Wetland => Some(0.08, 0.7, 0, 5, 10),
            LandCover.Park => Some(0.12, 0.25, 0.1, 9, 19),
            LandCover.Gardens => Some(0.2, 0.6, 0.05, 3, 7),
            LandCover.Orchard => Some(0.85, 0, 0, 3.5, 5),
            LandCover.Vineyard => Some(0.5, 1, 0, 0, 0),
            LandCover.Town => Some(0.1, 0.45, 0.1, 5, 13),
            LandCover.Works => Some(0.015, 0.4, 0, 6, 12),
            LandCover.Meadow or LandCover.Unknown => Some(0.004, 0.4, 0, 7, 14),
            _ => null,
        };
    }

    private static Plant Grow(Point at, PlantKind kind, double low, double high, Func<int, double> random) => new(at.X, at.Z, kind,
        low + (high - low) * random(4), random(5) * Math.Tau, random(6), random(7));

    private bool IsFree(Point place, bool single)
    {
        if (_treeless.TryGetValue(BucketOf(place.X, place.Z), out var circles) && circles.Any(c => (c.At - place).Length < c.Radius)) return false;
        // A tree that is on the map stands where it stands, only not in the way of trains.
        var clearance = single ? TrackClearance / 2 : TrackClearance;
        if (Around(_track, place, TrackClearance).Any(p => (p - place).Length < clearance)) return false;
        if (Around(_roads, place, 20).Any(r => (r.At - place).Length < r.Reach)) return false;
        return !Around(_buildings, place, Bucket).Any(b => Covers(b, place, AtWalls));
    }

    /// <summary>Metres that the ground is higher or lower than the map knows: small humps, none beside a track. The sizes are estimates.</summary>
    public double Hump(double x, double z)
    {
        const double level = 7, free = 18; // m from the track up to which there are none, and from which on they are as high as they get
        var place = new Point(x, z);
        // Asked for every corner of the landscape, so without anything that has to be thrown away afterwards.
        var (away, low, high) = (free, BucketOf(x - free, z - free), BucketOf(x + free, z + free));
        for (var i = low.Item1; i <= high.Item1; i++)
            for (var j = low.Item2; j <= high.Item2; j++)
                if (_track.TryGetValue((i, j), out var points))
                    foreach (var point in points) away = Math.Min(away, (point - place).Length);
        if (away <= level) return 0;
        var wave = Math.Sin(x / 5.3 + 1.7 * Math.Sin(z / 11.0)) * Math.Sin(z / 6.1 + 1.3 * Math.Sin(x / 9.0)) + 0.8 * Math.Sin(x / 17.0 + Math.Sin(z / 23.0)) * Math.Sin(z / 14.0);
        return 0.16 * wave * Math.Min(1, (away - level) / (free - level));
    }

    /// <summary>Whether grass can grow at a place: not in the ballast, on roads and platforms, or in a house.</summary>
    public bool HasGrass(double x, double z)
    {
        var place = new Point(x, z);
        // It creeps into the edge of the ballast, here more and there less.
        var clearance = GrassClearance - 0.45 * (0.5 + 0.5 * Math.Sin(x * 0.9 + 2 * Math.Sin(z * 0.37)) * Math.Sin(z * 1.1 + 2 * Math.Sin(x * 0.29)));
        if (Around(_track, place, GrassClearance + 2).Any(p => (p - place).Length < clearance)) return false;
        // Trees keep away from the edge of a road, grass does not.
        if (Around(_roads, place, 20).Any(r => (r.At - place).Length < r.Reach - RoadClearance + 0.3)) return false;
        return !Around(_buildings, place, Bucket).Any(b => Covers(b, place, 0.15));
    }

    private bool StandsOnTrack(Building building) => IsNearTrack(building, BuildingClearance);

    /// <summary>Whether the middle of a track comes closer to the walls of a building than some metres.</summary>
    public bool IsNearTrack(Building building, double distance) =>
        Around(_track, new(building.X, building.Z), Math.Sqrt(building.Width * building.Width + building.Depth * building.Depth) / 2 + distance + 3)
            .Any(p => Covers(building, p, distance));

    private static bool Covers(Building building, Point place, double margin)
    {
        var (dx, dz) = (place.X - building.X, place.Z - building.Z);
        var (sin, cos) = Math.SinCos(building.Turn);
        return Math.Abs(dx * cos + dz * sin) < building.Width / 2 + margin && Math.Abs(dz * cos - dx * sin) < building.Depth / 2 + margin;
    }

    private static bool Inside(double x, double z, double minX, double minZ, double size) =>
        x >= minX && z >= minZ && x < minX + size && z < minZ + size;

    // ---- Things by where they are

    private static (int, int) BucketOf(double x, double z) => ((int)Math.Floor(x / Bucket), (int)Math.Floor(z / Bucket));

    private static void Add<T>(Dictionary<(int, int), List<T>> buckets, Point at, T item)
    {
        if (!buckets.TryGetValue(BucketOf(at.X, at.Z), out var list)) buckets[BucketOf(at.X, at.Z)] = list = [];
        list.Add(item);
    }

    private static IEnumerable<T> Around<T>(Dictionary<(int, int), List<T>> buckets, Point place, double reach) =>
        Within(buckets, place.X - reach, place.Z - reach, 2 * reach);

    private static IEnumerable<T> Within<T>(Dictionary<(int, int), List<T>> buckets, double minX, double minZ, double size)
    {
        var (low, high) = (BucketOf(minX, minZ), BucketOf(minX + size, minZ + size));
        for (var x = low.Item1; x <= high.Item1; x++)
            for (var z = low.Item2; z <= high.Item2; z++)
                if (buckets.TryGetValue((x, z), out var list))
                    foreach (var item in list) yield return item;
    }

    /// <summary>A number from 0 to 1 that only depends on the place and on what it is for.</summary>
    public static double Random(int column, int row, int purpose)
    {
        unchecked
        {
            var h = (uint)column * 0x9E3779B1u ^ (uint)row * 0x85EBCA77u ^ (uint)purpose * 0xC2B2AE3Du;
            h = (h ^ (h >> 15)) * 0x2C1B3C6Du;
            h = (h ^ (h >> 12)) * 0x297A2D39u;
            return (h ^ (h >> 15)) / 4294967296.0;
        }
    }
}
