using Weltgleis.Core.Network;
using Weltgleis.Core.Terrain;

namespace Weltgleis.Geo;

/// <summary>Adds heights from the terrain model to a network and cuts out the landscape around it.</summary>
public sealed class HeightImporter(DemTiles tiles)
{
    public const double GroundSpacing = 5;  // m between height samples along a way
    public const double TerrainCell = 5;    // m
    private const double Margin = 600;      // m of landscape around the track
    private const double EarthRadius = 6_371_000;

    /// <summary>The tiles under the area around the network.</summary>
    public static IEnumerable<(int, int)> TilesFor(NetworkData data)
    {
        var (minX, minZ, maxX, maxZ) = Area(data);
        for (var x = minX; x < maxX + 200; x += 200)
            for (var z = minZ; z < maxZ + 200; z += 200)
            {
                var (east, north) = ToUtm(data, Math.Min(x, maxX), Math.Min(z, maxZ));
                yield return DemTiles.TileOf(east, north);
            }
    }

    public (NetworkData Network, TerrainGrid Terrain) Import(NetworkData data)
    {
        double? Height(double x, double z)
        {
            var (east, north) = ToUtm(data, x, z);
            return tiles.Height(east, north);
        }

        var nodes = data.Nodes.ToDictionary(n => n.Id);
        var ways = data.Ways.Select(way => way with { Ground = Along(way, nodes, Height) }).ToArray();

        var (minX, minZ, maxX, maxZ) = Area(data);
        var centre = Height(0, 0) ?? ways.SelectMany(w => w.Ground!).FirstOrDefault(h => h is not null) ?? 0;
        var origin = Math.Round(centre);
        var terrain = TerrainGrid.Create(minX, minZ, TerrainCell,
            (int)Math.Ceiling((maxX - minX) / TerrainCell) + 1, (int)Math.Ceiling((maxZ - minZ) / TerrainCell) + 1,
            (float)origin, Height);

        var network = data with
        {
            Ways = ways,
            OriginHeight = origin,
            Attribution = "© OpenStreetMap contributors (ODbL), heights: Geobasis NRW (dl-de/zero-2.0)",
        };
        // The walls are found along the track as the game will lay it, with the detailed heights.
        network = network with { Walls = WallDetector.Detect(new TrackGraph(network), Height) };
        return (network, terrain);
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

    private static (double, double, double, double) Area(NetworkData data) => (
        Math.Floor(data.Nodes.Min(n => n.X) - Margin), Math.Floor(data.Nodes.Min(n => n.Z) - Margin),
        Math.Ceiling(data.Nodes.Max(n => n.X) + Margin), Math.Ceiling(data.Nodes.Max(n => n.Z) + Margin));

    /// <summary>Undoes the flat projection of <see cref="OsmImporter"/> and projects to UTM.</summary>
    private static (double, double) ToUtm(NetworkData data, double x, double z)
    {
        var latitude = data.OriginLatitude - z / EarthRadius * 180 / Math.PI;
        var longitude = data.OriginLongitude
            + x / (EarthRadius * Math.Cos(data.OriginLatitude * Math.PI / 180)) * 180 / Math.PI;
        return Utm.FromLatLon(latitude, longitude);
    }
}
