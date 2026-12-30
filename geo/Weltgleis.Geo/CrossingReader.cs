using System.Globalization;
using System.Text.Json;
using Weltgleis.Core.Network;

namespace Weltgleis.Geo;

/// <summary>
/// Level crossings from OpenStreetMap. Every track has its own node there; those that one road passes shortly after
/// each other are one crossing.
/// </summary>
internal sealed class CrossingReader
{
    private const double Beside = 45;      // m of road kept beyond the outermost track
    private const double SameRoad = 60;    // degrees, sharper turns are another road

    // The road network: every point with its neighbours and the way between them.
    private readonly Dictionary<long, List<(long To, JsonElement Way)>> _roads = [];
    private readonly Dictionary<long, Point> _places = [];

    private CrossingReader(IEnumerable<JsonElement> roads, Func<double, double, (double X, double Z)> project)
    {
        foreach (var way in roads)
        {
            if (!way.TryGetProperty("nodes", out var ids) || !way.TryGetProperty("geometry", out var geometry)) continue;
            var nodes = ids.EnumerateArray().Select(n => n.GetInt64()).ToArray();
            foreach (var (id, point) in nodes.Zip(geometry.EnumerateArray()))
            {
                var (x, z) = project(point.GetProperty("lat").GetDouble(), point.GetProperty("lon").GetDouble());
                _places[id] = new(x, z);
            }
            foreach (var (a, b) in nodes.Zip(nodes.Skip(1)))
                foreach (var (from, to) in new[] { (a, b), (b, a) })
                {
                    if (!_roads.TryGetValue(from, out var list)) _roads[from] = list = [];
                    list.Add((to, way));
                }
        }
    }

    /// <param name="elements">Everything in the Overpass answer.</param>
    /// <param name="isOnTrack">Whether a node belongs to a track.</param>
    public static CrossingData[] Read(IReadOnlyList<JsonElement> elements, Func<long, bool> isOnTrack,
        Func<double, double, (double X, double Z)> project)
    {
        var reader = new CrossingReader(elements.Where(e => OsmImporter.Type(e) == "way"
            && OsmImporter.Tag(e, "highway") is not (null or "construction" or "proposed" or "abandoned")), project);
        var nodes = elements.Where(e => OsmImporter.Type(e) == "node" && OsmImporter.Tag(e, "railway") is "level_crossing" or "crossing")
            .Where(e => isOnTrack(e.GetProperty("id").GetInt64()))
            .ToDictionary(e => e.GetProperty("id").GetInt64());
        var done = new HashSet<long>();
        var result = new List<CrossingData>();
        foreach (var id in nodes.Keys.Order())
            if (!done.Contains(id) && reader.Follow(id, nodes) is { } crossing)
            {
                done.UnionWith(crossing.Nodes);
                result.Add(crossing);
            }
        return [.. result];
    }

    private CrossingData? Follow(long start, Dictionary<long, JsonElement> crossings)
    {
        if (!_roads.TryGetValue(start, out var around)) return null;
        var (first, way) = around[0];
        var (ahead, passedAhead) = Walk(start, first, crossings);
        var back = Onward(first, start);
        var (behind, passedBehind) = back is { } next ? Walk(start, next, crossings) : ([], []);
        behind.Reverse();
        var road = behind.Append(_places[start]).Concat(ahead).ToList();
        if (road.Count < 2) return null;

        var ids = passedAhead.Append(start).Concat(passedBehind).Distinct().Order().ToArray();
        var tags = ids.Select(id => crossings[id]).ToList();
        bool Any(string key, params string[] values) => tags.Any(t => OsmImporter.Tag(t, key) is { } v && values.Contains(v));
        var kind = OsmImporter.Tag(way, "highway")!;
        var barrier = Any("crossing:barrier", "full", "double_half", "gate", "gates") ? "full"
            : Any("crossing:barrier", "half", "yes") ? "half" : null;
        return new CrossingData
        {
            Id = ids[0],
            Nodes = ids,
            Road = road.Select(p => new[] { Math.Round(p.X, 2), Math.Round(p.Z, 2) }).ToArray(),
            Width = Width(way, kind),
            Unpaved = IsUnpaved(way, kind),
            Barrier = barrier,
            // Often only the barrier is on the map, and those that move by themselves come with lights.
            Crosses = Any("crossing:saltire", "yes") || Any("railway", "level_crossing") && !Any("crossing:saltire", "no"),
            Lights = Any("crossing:light", "yes") || barrier == "half" && !Any("crossing:light", "no"),
        };
    }

    /// <summary>Along the road until it is far enough from the last track.</summary>
    private (List<Point> Road, List<long> Passed) Walk(long from, long to, Dictionary<long, JsonElement> crossings)
    {
        var (road, passed, way) = (new List<Point>(), new List<long>(), 0.0);
        var seen = new HashSet<long> { from };
        while (seen.Add(to))
        {
            var (a, b) = (_places[from], _places[to]);
            var step = (b - a).Length;
            if (way + step >= Beside)
            {
                road.Add(a + (b - a) * ((Beside - way) / step));
                break;
            }
            road.Add(b);
            way += step;
            if (crossings.ContainsKey(to))
            {
                passed.Add(to);
                way = 0;
            }
            if (Onward(from, to) is not { } next) break;
            (from, to) = (to, next);
        }
        return (road, passed);
    }

    /// <summary>The straightest way on, or null where the road ends.</summary>
    private long? Onward(long from, long at)
    {
        var heading = _places[at] - _places[from];
        var next = _roads[at].Where(n => n.To != from)
            .Select(n => (n.To, Turn: Point.Angle(heading, _places[n.To] - _places[at])))
            .Where(n => n.Turn < SameRoad).OrderBy(n => n.Turn).Select(n => (long?)n.To).FirstOrDefault();
        return next;
    }

    internal static bool IsUnpaved(JsonElement way, string kind) => OsmImporter.Tag(way, "surface") is { } surface
        ? surface is not ("asphalt" or "concrete" or "paved" or "paving_stones" or "sett") : kind == "track";

    /// <summary>In metres. Where the map does not say, usual values for the kind of road (estimates).</summary>
    internal static double Width(JsonElement way, string kind)
    {
        double Number(string key) => double.TryParse(OsmImporter.Tag(way, key), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;
        if (Number("width") is >= 1 and <= 30 and var width) return width;
        if (Number("lanes") is >= 1 and <= 8 and var lanes) return lanes * 3.25;
        return kind switch
        {
            "footway" or "path" or "cycleway" or "steps" or "pedestrian" or "bridleway" => 2.5,
            "track" or "service" => 3.5,
            "motorway" or "trunk" or "primary" or "secondary" => 6.5,
            _ => 5.5,
        };
    }
}
