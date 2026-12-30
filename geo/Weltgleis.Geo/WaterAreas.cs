using System.Text.Json;
using Weltgleis.Core.Network;

namespace Weltgleis.Geo;

/// <summary>Rivers and lakes from OpenStreetMap, in the local coordinates of a route.</summary>
public sealed class WaterAreas
{
    private readonly List<AreaShape> _areas = [];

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
        foreach (var element in list.Where(e => OsmImporter.Tag(e, "natural") == "water"))
            if (AreaShape.Read(element, p => Project(p, originLatitude, originLongitude)) is { } area) result._areas.Add(area);
        return result;
    }

    internal static Point Project(JsonElement point, double originLatitude, double originLongitude) =>
        Projection.ToLocal(originLatitude, originLongitude, new(point.GetProperty("lat").GetDouble(), point.GetProperty("lon").GetDouble()));

    /// <summary>Which corners of a grid are wet, row by row.</summary>
    public bool[] Rasterize(double minX, double minZ, double cell, int columns, int rows)
    {
        var wet = new bool[columns * rows];
        foreach (var area in _areas) area.Fill(minX, minZ, cell, columns, rows, (column, row) => wet[row * columns + column] = true);
        return wet;
    }
}
