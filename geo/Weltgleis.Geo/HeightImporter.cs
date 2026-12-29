using Weltgleis.Core.Network;
using Weltgleis.Core.Terrain;

namespace Weltgleis.Geo;

/// <summary>Adds heights from the terrain model to a network and cuts out the landscape along it.</summary>
public sealed class HeightImporter(DemTiles tiles)
{
    public const double GroundSpacing = 5;           // m between height samples along a way
    private const double Block = 100;                // m, resolution of "near the track"
    private const double LargeArea = 40_000_000;     // m2, beyond this the landscape is stored more coarsely
    private const double EarthRadius = 6_371_000;

    /// <summary>The tiles within the margin of the tracks.</summary>
    public static IEnumerable<(int, int)> TilesFor(NetworkData data, double margin) =>
        Corridor(data, margin).SelectMany(block => new[] { (0, 0), (1, 0), (0, 1), (1, 1) }.Select(corner =>
        {
            var (east, north) = ToUtm(data, (block.X + corner.Item1) * Block, (block.Z + corner.Item2) * Block);
            return DemTiles.TileOf(east, north);
        })).Distinct();

    /// <param name="data">The network without heights.</param>
    /// <param name="water">Rivers and lakes, if known.</param>
    /// <param name="margin">How far from the tracks the landscape is measured, in metres.</param>
    public (NetworkData Network, TerrainGrid Terrain) Import(NetworkData data, WaterAreas? water, double margin)
    {
        double? Height(double x, double z)
        {
            var (east, north) = ToUtm(data, x, z);
            return tiles.Height(east, north);
        }

        var nodes = data.Nodes.ToDictionary(n => n.Id);
        var ways = data.Ways.Select(way => way with { Ground = Along(way, nodes, Height) }).ToArray();

        var near = Corridor(data, margin).ToHashSet();
        var (minX, minZ) = (near.Min(b => b.X) * Block, near.Min(b => b.Z) * Block);
        var (maxX, maxZ) = ((near.Max(b => b.X) + 1) * Block, (near.Max(b => b.Z) + 1) * Block);
        var cell = (maxX - minX) * (maxZ - minZ) > LargeArea ? 10.0 : 5.0;
        var (columns, rows) = ((int)Math.Ceiling((maxX - minX) / cell) + 1, (int)Math.Ceiling((maxZ - minZ) / cell) + 1);

        var centre = Height(0, 0) ?? ways.SelectMany(w => w.Ground!).FirstOrDefault(h => h is not null) ?? 0;
        var origin = Math.Round(centre);
        var terrain = TerrainGrid.Create(minX, minZ, cell, columns, rows, (float)origin, (x, z) =>
            near.Contains(((int)Math.Floor(x / Block), (int)Math.Floor(z / Block))) ? Height(x, z) : null);
        terrain.FillGaps();
        if (water is not null)
        {
            var wet = water.Rasterize(minX, minZ, cell, columns, rows);
            terrain.MarkWater((x, z) => wet[(int)Math.Round((z - minZ) / cell) * columns + (int)Math.Round((x - minX) / cell)]);
            terrain.LevelWater();
        }

        var network = data with
        {
            Ways = ways,
            OriginHeight = origin,
            Attribution = $"© OpenStreetMap contributors (ODbL), heights: {tiles.Source.Attribution}",
        };
        // The walls are found along the track as the game will lay it, with the detailed heights.
        network = network with { Walls = WallDetector.Detect(new TrackGraph(network), Height) };
        return (network, terrain);
    }

    /// <summary>The blocks of the plane that lie within the margin of a track.</summary>
    private static IEnumerable<(int X, int Z)> Corridor(NetworkData data, double margin)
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

    private static double?[] Along(WayData way, Dictionary<long, NodeData> nodes, Func<double, double, double?> height)
    {
        var points = way.Nodes.Select(id => nodes[id]).ToArray();
        var lengths = points.Zip(points.Skip(1), (a, b) => Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Z - a.Z) * (b.Z - a.Z))).ToArray();
        var total = lengths.Sum();
        var count = Math.Max(2, (int)Math.Ceiling(total / GroundSpacing) + 1);
        var result = new double?[count];
        var (segment, before) = (0, 0.0);
        for (var i = 0; i < count; i++)
        {
            var target = total * i / (count - 1);
            while (segment < lengths.Length - 1 && before + lengths[segment] < target) before += lengths[segment++];
            var t = lengths[segment] == 0 ? 0 : Math.Clamp((target - before) / lengths[segment], 0, 1);
            var (a, b) = (points[segment], points[segment + 1]);
            result[i] = height(a.X + (b.X - a.X) * t, a.Z + (b.Z - a.Z) * t) is { } h ? Math.Round(h, 2) : null;
        }
        return result;
    }

    /// <summary>Undoes the flat projection of <see cref="OsmImporter"/> and projects to UTM.</summary>
    private static (double, double) ToUtm(NetworkData data, double x, double z)
    {
        var latitude = data.OriginLatitude - z / EarthRadius * 180 / Math.PI;
        var longitude = data.OriginLongitude
            + x / (EarthRadius * Math.Cos(data.OriginLatitude * Math.PI / 180)) * 180 / Math.PI;
        return Utm.FromLatLon(latitude, longitude);
    }
}
