using System.Globalization;
using System.Text.Json;
using Weltgleis.Core.Network;
using Weltgleis.Core.Units;

namespace Weltgleis.Geo;

/// <summary>Turns an Overpass API answer (railway=rail ways with geometry, plus nodes) into a network.</summary>
public static class OsmImporter
{
    private const double EarthRadius = 6_371_000;

    public static NetworkData Import(string overpassJson, string name, string from, string to)
    {
        using var document = JsonDocument.Parse(overpassJson);
        var elements = document.RootElement.GetProperty("elements").EnumerateArray().ToList();
        var ways = elements.Where(e => Type(e) == "way" && Tag(e, "railway") == "rail").ToList();
        if (ways.Count == 0) throw new InvalidDataException("The file contains no railway=rail ways.");

        // Node id to latitude and longitude, from the geometry of the ways.
        var positions = new SortedDictionary<long, (double Lat, double Lon)>();
        foreach (var way in ways)
            foreach (var (id, point) in way.GetProperty("nodes").EnumerateArray().Zip(way.GetProperty("geometry").EnumerateArray()))
                positions[id.GetInt64()] = (Number(point, "lat"), Number(point, "lon"));

        var lat0 = Math.Round((positions.Values.Min(p => p.Lat) + positions.Values.Max(p => p.Lat)) / 2, 5);
        var lon0 = Math.Round((positions.Values.Min(p => p.Lon) + positions.Values.Max(p => p.Lon)) / 2, 5);
        // A flat projection around the middle of the area; good enough for a few tens of kilometres.
        (double X, double Z) Project(double lat, double lon) => (
            Math.Round((lon - lon0) * Math.PI / 180 * Math.Cos(lat0 * Math.PI / 180) * EarthRadius, 2),
            Math.Round(-(lat - lat0) * Math.PI / 180 * EarthRadius, 2));

        var switches = elements.Where(e => Type(e) == "node" && Tag(e, "railway") == "switch")
            .Select(e => e.GetProperty("id").GetInt64()).ToHashSet();

        return new NetworkData
        {
            Format = NetworkData.CurrentFormat,
            Name = name,
            Attribution = "© OpenStreetMap contributors (ODbL)",
            OriginLatitude = lat0,
            OriginLongitude = lon0,
            From = from,
            To = to,
            Nodes = positions.Select(p =>
            {
                var (x, z) = Project(p.Value.Lat, p.Value.Lon);
                return new NodeData(p.Key, x, z, switches.Contains(p.Key));
            }).ToArray(),
            Ways = ways.Select(ReadWay).ToArray(),
            Stations = elements
                .Where(e => Type(e) == "node" && Tag(e, "railway") is "station" or "halt" && Tag(e, "name") is not null)
                .Select(e =>
                {
                    var (x, z) = Project(Number(e, "lat"), Number(e, "lon"));
                    return new StationData(e.GetProperty("id").GetInt64(), Tag(e, "name")!, x, z);
                }).ToArray(),
        };
    }

    private static WayData ReadWay(JsonElement way)
    {
        var both = Speed(Tag(way, "maxspeed"));
        return new WayData
        {
            Id = way.GetProperty("id").GetInt64(),
            Nodes = way.GetProperty("nodes").EnumerateArray().Select(n => n.GetInt64()).ToArray(),
            SpeedForward = Speed(Tag(way, "maxspeed:forward")) is > 0 and var f ? f : both,
            SpeedBackward = Speed(Tag(way, "maxspeed:backward")) is > 0 and var b ? b : both,
            Electrified = Tag(way, "electrified") is "contact_line",
            Bridge = Tag(way, "bridge") is not (null or "no"),
            Tunnel = Tag(way, "tunnel") is not (null or "no"),
            Service = Tag(way, "service") is "yard" or "siding" or "spur",
            Direction = Tag(way, "railway:preferred_direction") switch { "forward" => 1, "backward" => -1, _ => 0 },
        };
    }

    /// <summary>OSM speeds are km/h unless a unit is given. Returns m/s, 0 if unknown.</summary>
    public static double Speed(string? text)
    {
        if (text is null) return 0;
        var parts = text.Split(' ');
        if (!double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || value <= 0)
            return 0;
        var kmh = parts.Length > 1 && parts[1] == "mph" ? value * 1.609344 : value;
        return Math.Round(SpeedConversion.ToMetresPerSecond(kmh), 4);
    }

    private static string Type(JsonElement e) => e.GetProperty("type").GetString()!;
    private static double Number(JsonElement e, string key) => e.GetProperty(key).GetDouble();

    private static string? Tag(JsonElement e, string key) =>
        e.TryGetProperty("tags", out var tags) && tags.TryGetProperty(key, out var value) ? value.GetString() : null;
}
