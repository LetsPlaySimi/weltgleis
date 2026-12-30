using Weltgleis.Core.Network;
using Weltgleis.Core.Terrain;

namespace Weltgleis.Geo;

/// <summary>Adds heights from the terrain model to a network and cuts out the landscape along it.</summary>
public sealed class HeightImporter(IElevation elevation)
{
    public const double GroundSpacing = 5;           // m between height samples along a way
    private const double Block = 100;                // m, resolution of "near the track"
    private const double LargeArea = 40_000_000, HugeArea = 4_000_000_000; // m2, stored more and more coarsely
    private const double DetailedSpacing = 2;        // m, coarser models do not show walls

    /// <summary>Places all over the area within the margin of the tracks, 100 m apart.</summary>
    public static IEnumerable<GeoPoint> Area(NetworkData data, double margin) =>
        Corridor(data, margin)
            .SelectMany(b => new[] { (b.X, b.Z), (b.X + 1, b.Z), (b.X, b.Z + 1), (b.X + 1, b.Z + 1) })
            .Distinct()
            .Select(corner => ToGeo(data, corner.Item1 * Block, corner.Item2 * Block));

    /// <param name="data">The network without heights.</param>
    /// <param name="water">Rivers and lakes, if known.</param>
    /// <param name="margin">How far from the tracks the landscape is measured, in metres.</param>
    /// <param name="progress">Told how far it is, from 0 to 1.</param>
    public (NetworkData Network, TerrainGrid Terrain) Import(NetworkData data, WaterAreas? water, double margin,
        Action<double>? progress = null)
    {
        double? Height(double x, double z)
        {
            var place = ToGeo(data, x, z);
            return elevation.Height(place.Latitude, place.Longitude);
        }

        var curves = new TrackCurves(data);
        var ways = data.Ways.Select(way => way with { Ground = Along(way, curves, Height) }).ToArray();

        var near = Corridor(data, margin).ToHashSet();
        var (minX, minZ) = (near.Min(b => b.X) * Block, near.Min(b => b.Z) * Block);
        var (maxX, maxZ) = ((near.Max(b => b.X) + 1) * Block, (near.Max(b => b.Z) + 1) * Block);
        var size = (maxX - minX) * (maxZ - minZ);
        var cell = size > HugeArea ? 20.0 : size > LargeArea || elevation.Spacing > DetailedSpacing ? 10.0 : 5.0;
        var (columns, rows) = ((int)Math.Ceiling((maxX - minX) / cell) + 1, (int)Math.Ceiling((maxZ - minZ) / cell) + 1);

        var centre = Height(0, 0) ?? ways.SelectMany(w => w.Ground!).FirstOrDefault(h => h is not null) ?? 0;
        var origin = Math.Round(centre);
        var row = double.NaN;
        var terrain = TerrainGrid.Create(minX, minZ, cell, columns, rows, (float)origin, (x, z) =>
        {
            if (z != row) progress?.Invoke(((row = z) - minZ) / (maxZ - minZ));
            return near.Contains(((int)Math.Floor(x / Block), (int)Math.Floor(z / Block))) ? Height(x, z) : null;
        });

        terrain.FillGaps();
        if (water is not null)
        {
            var wet = water.Rasterize(minX, minZ, cell, columns, rows);
            terrain.MarkWater((x, z) => wet[(int)Math.Round((z - minZ) / cell) * columns + (int)Math.Round((x - minX) / cell)]);
            terrain.LevelWater();
            var sea = water.Sea?.Rasterize(minX, minZ, cell, columns, rows, (column, row) =>
                near.Contains(((int)Math.Floor((minX + column * cell) / Block), (int)Math.Floor((minZ + row * cell) / Block))));
            if (sea is not null) terrain.MarkSea(sea);
        }

        var network = data with
        {
            Ways = ways,
            OriginHeight = origin,
            HeightSpacing = elevation.Spacing > DetailedSpacing ? elevation.Spacing : null,
            Attribution = $"© OpenStreetMap contributors (ODbL), heights: {elevation.Attribution}",
        };
        // The walls are found along the track as the game will lay it, with the detailed heights.
        if (elevation.Spacing <= DetailedSpacing)
            network = network with { Walls = WallDetector.Detect(new TrackGraph(network), Height) };
        return (network, terrain);
    }

    /// <summary>The blocks of the plane that lie within the margin of a track.</summary>
    internal static IEnumerable<(int X, int Z)> Corridor(NetworkData data, double margin)
    {
        var nodes = data.Nodes.ToDictionary(n => n.Id);
        var blocks = new HashSet<(int, int)>();
        var reach = (int)Math.Ceiling(margin / Block);
        foreach (var way in data.Ways)
            foreach (var (from, to) in way.Nodes.Zip(way.Nodes.Skip(1)))
            {
                var (a, b) = (nodes[from], nodes[to]);
                var steps = Math.Max(1, (int)(Math.Max(Math.Abs(b.X - a.X), Math.Abs(b.Z - a.Z)) / Block * 2));
                for (var i = 0; i <= steps; i++)
                {
                    var (x, z) = (a.X + (b.X - a.X) * i / steps, a.Z + (b.Z - a.Z) * i / steps);
                    var (bx, bz) = ((int)Math.Floor(x / Block), (int)Math.Floor(z / Block));
                    for (var dx = -reach; dx <= reach; dx++)
                        for (var dz = -reach; dz <= reach; dz++)
                            if (dx * dx + dz * dz <= reach * reach) blocks.Add((bx + dx, bz + dz));
                }
            }
        return blocks;
    }

    private static double?[] Along(WayData way, TrackCurves curves, Func<double, double, double?> height)
    {
        var lengths = way.Nodes.Zip(way.Nodes.Skip(1), (a, b) => (curves[b] - curves[a]).Length).ToArray();
        var total = lengths.Sum();
        var count = Math.Max(2, (int)Math.Ceiling(total / GroundSpacing) + 1);
        var result = new double?[count];
        var (segment, before) = (0, 0.0);
        for (var i = 0; i < count; i++)
        {
            var target = total * i / (count - 1);
            while (segment < lengths.Length - 1 && before + lengths[segment] < target) before += lengths[segment++];
            var t = lengths[segment] == 0 ? 0 : Math.Clamp((target - before) / lengths[segment], 0, 1);
            var place = way.Nodes[segment] == way.Nodes[segment + 1] ? curves[way.Nodes[segment]]
                : curves.At(way.Nodes[segment], way.Nodes[segment + 1], t);
            result[i] = height(place.X, place.Z) is { } h ? Math.Round(h, 2) : null;
        }
        return result;
    }

    private static GeoPoint ToGeo(NetworkData data, double x, double z) =>
        Projection.ToGeo(data.OriginLatitude, data.OriginLongitude, new Point(x, z));
}
