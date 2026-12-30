using System.Text.Json;
using Weltgleis.Core.Network;

namespace Weltgleis.Geo;

/// <summary>Rivers and lakes from OpenStreetMap, in the local coordinates of a route.</summary>
public sealed class WaterAreas
{
    private const double EarthRadius = 6_371_000;

    // The edges of each water area. Outer and inner rings together: a point is wet if it lies inside an odd
    // number of rings.
    private readonly List<List<(Point A, Point B)>> _areas = [];

    /// <summary>The shore of the sea, if it is near.</summary>
    public Coastline? Sea { get; private set; }

    /// <summary>Reads an Overpass answer with "out geom" for natural=water ways and relations.</summary>
    public static WaterAreas FromOverpass(string json, double originLatitude, double originLongitude)
    {
        using var map = new MapData([json]);
        return FromElements(map.Elements, originLatitude, originLongitude);
    }

    /// <summary>The same from a list of elements, in which there may be other things than water.</summary>
    public static WaterAreas FromElements(IEnumerable<JsonElement> elements, double originLatitude, double originLongitude)
    {
        var list = elements.ToList();
        var result = new WaterAreas { Sea = Coastline.FromElements(list, originLatitude, originLongitude) };
        List<(Point, Point)> Edges(JsonElement geometry)
        {
            var points = geometry.EnumerateArray().Where(p => p.ValueKind == JsonValueKind.Object).Select(p => Project(p, originLatitude, originLongitude)).ToList();
            return points.Zip(points.Skip(1)).ToList();
        }

        foreach (var element in list)
        {
            if (OsmImporter.Tag(element, "natural") != "water") continue;
            if (element.TryGetProperty("members", out var members))
            {
                result._areas.Add(members.EnumerateArray()
                    .Where(m => m.TryGetProperty("geometry", out _))
                    .SelectMany(m => Edges(m.GetProperty("geometry"))).ToList());
            }
            else if (element.TryGetProperty("geometry", out var geometry))
            {
                var edges = Edges(geometry);
                // A way that does not close is only part of an outline.
                if (edges.Count > 2 && (edges[0].Item1 - edges[^1].Item2).Length < 0.5) result._areas.Add(edges);
            }
        }
        return result;
    }

    internal static Point Project(JsonElement point, double originLatitude, double originLongitude) => new(
        (point.GetProperty("lon").GetDouble() - originLongitude) * Math.PI / 180
            * Math.Cos(originLatitude * Math.PI / 180) * EarthRadius,
        -(point.GetProperty("lat").GetDouble() - originLatitude) * Math.PI / 180 * EarthRadius);

    /// <summary>Which corners of a grid are wet, row by row.</summary>
    public bool[] Rasterize(double minX, double minZ, double cell, int columns, int rows)
    {
        var wet = new bool[columns * rows];
        foreach (var area in _areas)
        {
            var crossings = new List<double>[rows];
            foreach (var (a, b) in area)
            {
                if (a.Z == b.Z) continue;
                var (low, high) = (Math.Min(a.Z, b.Z), Math.Max(a.Z, b.Z));
                for (var row = Math.Max(0, (int)Math.Ceiling((low - minZ) / cell)); row < rows; row++)
                {
                    var z = minZ + row * cell;
                    if (z >= high) break;
                    (crossings[row] ??= []).Add(a.X + (b.X - a.X) * (z - a.Z) / (b.Z - a.Z));
                }
            }
            for (var row = 0; row < rows; row++)
            {
                if (crossings[row] is not { } xs) continue;
                xs.Sort();
                for (var i = 0; i + 1 < xs.Count; i += 2)
                    for (var column = Math.Max(0, (int)Math.Ceiling((xs[i] - minX) / cell));
                         column < columns && minX + column * cell < xs[i + 1]; column++)
                        wet[row * columns + column] = true;
            }
        }
        return wet;
    }
}
