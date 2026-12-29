using System.Globalization;
using System.Text.Json;

/// <summary>A point on the sampled route. Distances in metres.</summary>
record Sample(double Distance, double Lat, double Lon, bool Bridge, bool Tunnel);

static class Track
{
    const double SpacingMetres = 10;

    public static double Metres((double Lat, double Lon) a, (double Lat, double Lon) b)
    {
        const double r = 6_371_000, rad = Math.PI / 180;
        var x = (b.Lon - a.Lon) * rad * Math.Cos((a.Lat + b.Lat) / 2 * rad);
        var y = (b.Lat - a.Lat) * rad;
        return r * Math.Sqrt(x * x + y * y);
    }

    /// <summary>Shortest path over the ways of one line number, resampled at a fixed spacing.</summary>
    public static void Extract(string osmFile, string lineRef, (double, double) from, (double, double) to, string outDir)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(osmFile));
        var elements = doc.RootElement.GetProperty("elements").EnumerateArray().ToList();
        var graph = new Dictionary<(double, double), List<((double, double) Node, Dictionary<string, string> Tags)>>();

        foreach (var way in elements.Where(e => e.GetProperty("type").GetString() == "way"))
        {
            var tags = Tags(way);
            // Ways without the line number stay usable (switches, station tracks) but cost more.
            tags["penalty"] = tags.GetValueOrDefault("ref") == lineRef ? "1" : "5";
            var points = way.GetProperty("geometry").EnumerateArray()
                .Select(p => (p.GetProperty("lat").GetDouble(), p.GetProperty("lon").GetDouble())).ToList();
            for (var i = 1; i < points.Count; i++)
            {
                graph.TryAdd(points[i - 1], []);
                graph.TryAdd(points[i], []);
                graph[points[i - 1]].Add((points[i], tags));
                graph[points[i]].Add((points[i - 1], tags));
            }
        }

        bool OnLine((double, double) n) => graph[n].Any(edge => edge.Tags["penalty"] == "1");
        var start = graph.Keys.Where(OnLine).MinBy(n => Metres(n, from));
        var goal = graph.Keys.Where(OnLine).MinBy(n => Metres(n, to));
        var best = new Dictionary<(double, double), double> { [start] = 0 };
        var previous = new Dictionary<(double, double), ((double, double) Node, Dictionary<string, string> Tags)>();
        var queue = new PriorityQueue<(double, double), double>();
        queue.Enqueue(start, 0);
        while (queue.TryDequeue(out var node, out var cost))
        {
            if (cost > best[node]) continue;
            foreach (var (next, tags) in graph[node])
            {
                var candidate = cost + Metres(node, next) * double.Parse(tags["penalty"], CultureInfo.InvariantCulture);
                if (best.TryGetValue(next, out var known) && known <= candidate) continue;
                best[next] = candidate;
                previous[next] = (node, tags);
                queue.Enqueue(next, candidate);
            }
        }
        if (!previous.ContainsKey(goal)) throw new InvalidOperationException("No connected path found.");

        var edges = new List<((double Lat, double Lon) A, (double Lat, double Lon) B, Dictionary<string, string> Tags)>();
        for (var n = goal; n != start; n = previous[n].Node) edges.Add((previous[n].Node, n, previous[n].Tags));
        edges.Reverse();

        var samples = new List<Sample>();
        double travelled = 0, next_ = 0;
        foreach (var (a, b, tags) in edges)
        {
            var length = Metres(a, b);
            for (; next_ <= travelled + length; next_ += SpacingMetres)
            {
                var t = length == 0 ? 0 : (next_ - travelled) / length;
                samples.Add(new(next_, a.Lat + (b.Lat - a.Lat) * t, a.Lon + (b.Lon - a.Lon) * t,
                    Yes(tags, "bridge"), Yes(tags, "tunnel")));
            }
            travelled += length;
        }

        var inv = CultureInfo.InvariantCulture;
        File.WriteAllLines(Path.Combine(outDir, "points.txt"),
            samples.Select(s => string.Create(inv, $"{s.Lon:F7} {s.Lat:F7}")));
        File.WriteAllLines(Path.Combine(outDir, "samples.csv"),
            samples.Select(s => string.Create(inv, $"{s.Distance},{s.Lat:F7},{s.Lon:F7},{(s.Bridge ? 1 : 0)},{(s.Tunnel ? 1 : 0)}")));

        Report(elements, edges, travelled, outDir);
    }

    static void Report(List<JsonElement> elements,
        List<((double Lat, double Lon) A, (double Lat, double Lon) B, Dictionary<string, string> Tags)> edges,
        double total, string outDir)
    {
        double Share(Func<Dictionary<string, string>, bool> has) =>
            100 * edges.Where(e => has(e.Tags)).Sum(e => Metres(e.A, e.B)) / total;

        var onPath = edges.Select(e => e.B).Append(edges[0].A).ToHashSet();
        var signals = elements
            .Where(e => e.GetProperty("type").GetString() == "node" && e.TryGetProperty("tags", out _))
            .Where(e => Tags(e).GetValueOrDefault("railway") == "signal")
            .Where(e => onPath.Contains((e.GetProperty("lat").GetDouble(), e.GetProperty("lon").GetDouble())))
            .Select(Tags).ToList();
        int Count(string key) => signals.Count(s => s.ContainsKey(key));

        var lines = new[]
        {
            $"length_km={total / 1000:F2}",
            $"maxspeed_percent={Share(t => t.Keys.Any(k => k == "maxspeed" || k.StartsWith("maxspeed:"))):F0}",
            $"electrified_percent={Share(t => t.ContainsKey("electrified")):F0}",
            $"gauge_percent={Share(t => t.ContainsKey("gauge")):F0}",
            $"bridge_percent={Share(t => Yes(t, "bridge")):F1}",
            $"tunnel_percent={Share(t => Yes(t, "tunnel")):F1}",
            $"signals_on_track={signals.Count}",
            $"main_signals={Count("railway:signal:main")}",
            $"distant_signals={Count("railway:signal:distant")}",
            $"combined_signals={Count("railway:signal:combined")}",
            $"signals_with_direction={Count("railway:signal:direction")}",
        };
        File.WriteAllLines(Path.Combine(outDir, "osm-report.txt"), lines);
        Console.WriteLine(string.Join(Environment.NewLine, lines));
    }

    static bool Yes(Dictionary<string, string> tags, string key) =>
        tags.TryGetValue(key, out var value) && value != "no";

    static Dictionary<string, string> Tags(JsonElement e) =>
        e.TryGetProperty("tags", out var tags)
            ? tags.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString() ?? "")
            : [];
}
