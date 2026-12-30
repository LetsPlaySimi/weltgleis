using System.Text.Json;

namespace Weltgleis.Geo;

/// <summary>
/// Reduces the tracks of OpenStreetMap to an overview: which stations are neighbours, and which sections lie between
/// junctions. From every station the tracks are followed, never reversing, until they reach the next station.
/// Parallel tracks lead to the same neighbour and so become one line.
/// </summary>
public sealed class RailNetworkBuilder
{
    // All lengths in metres, all estimates that fit German stations.
    private static readonly double[] StationRadii = [150, 250, 400];
    private const double Spacing = 100;       // between points, so that no station lies unnoticed beside a long straight
    private const double SameStation = 500;   // between nodes of one name that are one station
    private const double FurthestNeighbour = 120_000;
    private const double MaxTurn = 40;        // degrees, more would be reversing
    private const double Tolerance = 15;      // the drawn line may be this far off
    private const double Bypass = 600;        // a station this far beside a line is not on it

    private readonly Dictionary<long, int> _index = [];
    private readonly List<GeoPoint> _points = [];
    private readonly List<List<(int To, float Length, bool Electrified)>> _links = [];
    private readonly HashSet<long> _ways = [];
    private readonly Dictionary<long, NetworkStation> _stations = [];
    private string _date = "";

    /// <summary>Adds an Overpass answer: ways with nodes and geometry, stations as nodes. Overlaps do not matter.</summary>
    public void Add(JsonDocument answer)
    {
        if (answer.RootElement.TryGetProperty("osm3s", out var about) && about.TryGetProperty("timestamp_osm_base", out var time)
            && time.GetString() is { Length: >= 10 } day) _date = day[..10];
        foreach (var element in answer.RootElement.GetProperty("elements").EnumerateArray())
        {
            if (OsmImporter.IsTrack(element)) AddWay(element);
            else if (OsmImporter.IsStation(element))
            {
                var id = element.GetProperty("id").GetInt64();
                _stations.TryAdd(id, new NetworkStation(id, element.GetProperty("tags").GetProperty("name").GetString()!,
                    element.GetProperty("lat").GetDouble(), element.GetProperty("lon").GetDouble()));
            }
        }
    }

    private void AddWay(JsonElement way)
    {
        if (!_ways.Add(way.GetProperty("id").GetInt64())) return;
        var electrified = way.GetProperty("tags").TryGetProperty("electrified", out var e) && e.GetString() is "contact_line";
        var before = -1;
        foreach (var (id, place) in way.GetProperty("nodes").EnumerateArray().Zip(way.GetProperty("geometry").EnumerateArray()))
        {
            if (!_index.TryGetValue(id.GetInt64(), out var node))
                _index[id.GetInt64()] = node = Point(new(place.GetProperty("lat").GetDouble(), place.GetProperty("lon").GetDouble()));
            if (before >= 0 && before != node) Track(before, node, electrified);
            before = node;
        }
    }

    private int Point(GeoPoint place)
    {
        _points.Add(place);
        _links.Add([]);
        return _points.Count - 1;
    }

    private void Track(int a, int b, bool electrified)
    {
        var (from, to) = (_points[a], _points[b]);
        var length = from.DistanceTo(to);
        var pieces = Math.Max(1, (int)Math.Ceiling(length / Spacing));
        var last = a;
        for (var i = 1; i <= pieces; i++)
        {
            var next = i == pieces ? b : Point(new(from.Latitude + (to.Latitude - from.Latitude) * i / pieces,
                from.Longitude + (to.Longitude - from.Longitude) * i / pieces));
            _links[last].Add((next, (float)(length / pieces), electrified));
            _links[next].Add((last, (float)(length / pieces), electrified));
            last = next;
        }
    }

    private sealed record Hop(int A, int B, double Length, List<GeoPoint> Line, bool Electrified);

    /// <summary>Where the tracks leave the surroundings of a station, by the neighbour that they lead to.</summary>
    private sealed record Exits(Dictionary<int, HashSet<(int From, int To)>> Of);

    public RailNetwork Build()
    {
        var stations = Merge(_stations.Values.OrderBy(s => s.Id));
        var zone = Zones(stations);
        var hops = new Dictionary<(int, int), Hop>();
        var found = new List<Hop>[stations.Count];
        var exits = new Exits[stations.Count];
        var members = Enumerable.Range(0, _points.Count).Where(p => zone[p] >= 0).ToLookup(p => zone[p]);
        Parallel.For(0, stations.Count, s =>
        {
            found[s] = Explore(s, members[s], stations, zone);
            exits[s] = FindExits(s, members[s], zone);
        });
        foreach (var hop in found.SelectMany(h => h))
        {
            var key = (Math.Min(hop.A, hop.B), Math.Max(hop.A, hop.B));
            if (!hops.TryGetValue(key, out var known) || hop.Length < known.Length - 0.5) hops[key] = hop;
        }
        RemoveShortcuts(hops, stations, exits);

        var neighbours = hops.Keys.SelectMany(k => new[] { (k.Item1, k.Item2), (k.Item2, k.Item1) }).ToLookup(k => k.Item1, k => k.Item2);
        var closed = new HashSet<(int At, int A, int B)>();
        foreach (var station in neighbours)
            foreach (var a in station)
            {
                var through = Through(station.Key, exits[station.Key].Of.GetValueOrDefault(a) ?? [], zone);
                foreach (var b in station)
                    if (b > a && exits[station.Key].Of.GetValueOrDefault(b)?.Overlaps(through) != true) closed.Add((station.Key, a, b));
            }

        var sections = Sections(hops.Values, stations, closed).OrderBy(s => s.Id, StringComparer.Ordinal).ToArray();
        var used = sections.SelectMany(s => s.Stations).ToHashSet();
        return new RailNetwork
        {
            Date = _date,
            Stations = stations.Where(s => used.Contains(s.Id)).ToArray(),
            Sections = sections,
            Reversals = closed.Select(c => new[] { stations[c.At].Id, stations[c.A].Id, stations[c.B].Id })
                .OrderBy(r => r[0]).ThenBy(r => r[1]).ThenBy(r => r[2]).ToArray(),
        };
    }

    /// <summary>For each way out of a station, which neighbours it leads to.</summary>
    private Exits FindExits(int station, IEnumerable<int> members, int[] zone)
    {
        var of = new Dictionary<int, HashSet<(int, int)>>();
        foreach (var exit in members.SelectMany(p => _links[p].Where(l => zone[l.To] != station).Select(l => (p, l.To))))
        {
            var seen = new HashSet<(int, int)> { exit };
            var open = new Stack<((int From, int At) State, double Way)>([(exit, 0)]);
            while (open.TryPop(out var next))
            {
                var ((from, at), way) = next;
                if (zone[at] >= 0)
                {
                    if (zone[at] == station) continue;
                    if (!of.TryGetValue(zone[at], out var set)) of[zone[at]] = set = [];
                    set.Add(exit);
                    continue;
                }
                if (way > FurthestNeighbour) continue;
                foreach (var (to, length, _) in _links[at])
                    if (to != from && Turn(from, at, to) <= MaxTurn && seen.Add((at, to))) open.Push(((at, to), way + length));
            }
        }
        return new Exits(of);
    }

    /// <summary>The ways out that a train can take which came in through one of the given ones.</summary>
    private HashSet<(int, int)> Through(int station, HashSet<(int From, int To)> entries, int[] zone)
    {
        var reached = new HashSet<(int, int)>();
        var seen = entries.Select(e => (From: e.To, At: e.From)).ToHashSet();
        var open = new Stack<(int From, int At)>(seen);
        while (open.TryPop(out var state))
            foreach (var (to, _, _) in _links[state.At])
            {
                if (to == state.From || Turn(state.From, state.At, to) > MaxTurn) continue;
                if (zone[to] != station) reached.Add((state.At, to));
                else if (seen.Add((state.At, to))) open.Push((state.At, to));
            }
        return reached;
    }

    /// <summary>Large stations often have several nodes of the same name, one for each level or company.</summary>
    private static List<NetworkStation> Merge(IEnumerable<NetworkStation> all)
    {
        var kept = new List<NetworkStation>();
        foreach (var name in all.GroupBy(s => s.Name))
        {
            var own = new List<NetworkStation>();
            foreach (var station in name)
                if (own.All(o => o.At.DistanceTo(station.At) > SameStation)) own.Add(station);
            kept.AddRange(own);
        }
        return kept;
    }

    /// <summary>For every point the station it belongs to, or -1.</summary>
    private int[] Zones(List<NetworkStation> stations)
    {
        const double cell = 0.01; // degrees, more than the largest radius except near the poles
        (int, int) CellOf(GeoPoint p) => ((int)Math.Floor(p.Latitude / cell), (int)Math.Floor(p.Longitude / cell));
        var cells = Enumerable.Range(0, _points.Count).ToLookup(i => CellOf(_points[i]));
        var zone = new int[_points.Count];
        var nearest = new double[_points.Count];
        Array.Fill(zone, -1);
        Array.Fill(nearest, double.PositiveInfinity);
        for (var s = 0; s < stations.Count; s++)
        {
            var at = stations[s].At;
            var (row, column) = CellOf(at);
            var near = new List<(int Point, double Distance)>();
            var across = (int)Math.Ceiling(StationRadii[^1] / (111_195 * cell * Math.Max(0.05, Math.Cos(at.Latitude * Math.PI / 180))));
            for (var dy = -1; dy <= 1; dy++)
                for (var dx = -across; dx <= across; dx++)
                    near.AddRange(cells[(row + dy, column + dx)].Select(p => (p, _points[p].DistanceTo(at))));
            var radius = StationRadii.FirstOrDefault(r => near.Any(n => n.Distance <= r));
            foreach (var (point, distance) in near)
                if (distance <= radius && distance < nearest[point]) (zone[point], nearest[point]) = (s, distance);
        }
        return zone;
    }

    /// <summary>Follows the tracks from a station in every direction to the next stations.</summary>
    private List<Hop> Explore(int station, IEnumerable<int> members, List<NetworkStation> stations, int[] zone)
    {
        var at = stations[station].At;
        var best = new Dictionary<(int From, int At), double>();
        var before = new Dictionary<(int, int), (int, int)>();
        var queue = new PriorityQueue<(int From, int At), double>();
        var reached = new Dictionary<int, (double Length, (int, int) State)>();
        foreach (var point in members)
            foreach (var (to, length, _) in _links[point])
            {
                if (zone[to] == station) continue;
                var cost = _points[point].DistanceTo(at) + length;
                if (best.TryAdd((point, to), cost)) queue.Enqueue((point, to), cost);
            }

        while (queue.TryDequeue(out var state, out var cost))
        {
            if (cost > best[state] || cost > FurthestNeighbour) continue;
            var here = zone[state.At];
            if (here == station) continue;
            if (here >= 0)
            {
                var total = cost + _points[state.At].DistanceTo(stations[here].At);
                if (!reached.TryGetValue(here, out var known) || total < known.Length) reached[here] = (total, state);
                continue;
            }
            foreach (var (to, length, _) in _links[state.At])
            {
                if (to == state.From || Turn(state.From, state.At, to) > MaxTurn) continue;
                var next = (state.At, to);
                if (best.TryGetValue(next, out var known) && known <= cost + length) continue;
                best[next] = cost + length;
                before[next] = state;
                queue.Enqueue(next, cost + length);
            }
        }

        var hops = new List<Hop>();
        foreach (var (other, (length, last)) in reached)
        {
            var path = new List<int> { last.Item2, last.Item1 };
            for (var state = last; before.TryGetValue(state, out var earlier); state = earlier) path.Add(earlier.Item1);
            path.Reverse();
            var (wired, whole) = (0.0, 0.0);
            foreach (var (a, b) in path.Zip(path.Skip(1)))
            {
                var link = _links[a].First(l => l.To == b);
                whole += link.Length;
                if (link.Electrified) wired += link.Length;
            }
            hops.Add(new Hop(station, other, length, Simplify(path.Select(p => _points[p]).ToList(), Tolerance), wired >= 0.95 * whole));
        }
        return hops;
    }

    /// <summary>Degrees between two pieces of track that meet.</summary>
    private double Turn(int a, int b, int c)
    {
        var flat = Math.Cos(_points[b].Latitude * Math.PI / 180);
        double Heading(GeoPoint p, GeoPoint q) => Math.Atan2((q.Longitude - p.Longitude) * flat, q.Latitude - p.Latitude);
        var turn = Heading(_points[b], _points[c]) - Heading(_points[a], _points[b]);
        return Math.Abs(Math.IEEERemainder(turn, 2 * Math.PI)) * 180 / Math.PI;
    }

    /// <summary>
    /// Drops connections that only pass by a station a little to the side, for example on the fast tracks of a line
    /// whose other tracks have the platforms. Their ways out then count for the station that they pass.
    /// </summary>
    private static void RemoveShortcuts(Dictionary<(int, int), Hop> hops, List<NetworkStation> stations, Exits[] exits)
    {
        var neighbours = hops.Values.SelectMany(h => new[] { (h.A, Hop: h), (h.B, Hop: h) })
            .GroupBy(p => p.Item1).ToDictionary(g => g.Key, g => g.Select(p => p.Hop).ToHashSet());
        foreach (var (key, hop) in hops.OrderByDescending(h => h.Value.Length).ToList())
        {
            var limit = hop.Length * 1.03 + 300;
            var best = new Dictionary<int, double> { [hop.A] = 0 };
            var before = new Dictionary<int, int>();
            var queue = new PriorityQueue<int, double>([(hop.A, 0)]);
            while (queue.TryDequeue(out var at, out var cost) && at != hop.B)
            {
                if (cost > best[at]) continue;
                foreach (var next in neighbours[at])
                {
                    if (next == hop) continue;
                    var (to, through) = (next.A == at ? next.B : next.A, cost + next.Length);
                    if (through > limit || best.TryGetValue(to, out var known) && known <= through) continue;
                    if (to != hop.B && FromLine(stations[to].At, hop.Line) > Bypass) continue;
                    best[to] = through;
                    before[to] = at;
                    queue.Enqueue(to, through);
                }
            }
            if (!best.ContainsKey(hop.B)) continue;
            var (last, second) = (before[hop.B], hop.B);
            while (before[second] != hop.A) second = before[second];
            Pass(hop.A, hop.B, second);
            Pass(hop.B, hop.A, last);
            hops.Remove(key);
            neighbours[hop.A].Remove(hop);
            neighbours[hop.B].Remove(hop);
        }

        void Pass(int station, int from, int to)
        {
            if (!exits[station].Of.TryGetValue(from, out var set)) return;
            if (exits[station].Of.TryGetValue(to, out var other)) other.UnionWith(set);
            else exits[station].Of[to] = [.. set];
        }
    }

    /// <summary>Joins the connections at stations where nothing branches off and trains can go on.</summary>
    private static IEnumerable<NetworkSection> Sections(IReadOnlyCollection<Hop> hops, List<NetworkStation> stations,
        HashSet<(int, int, int)> closed)
    {
        var at = hops.SelectMany(h => new[] { (h.A, Hop: h), (h.B, Hop: h) })
            .GroupBy(p => p.Item1).ToDictionary(g => g.Key, g => g.Select(p => p.Hop).ToList());
        bool GoesOn(int station)
        {
            if (at[station].Count != 2) return false;
            var ends = at[station].Select(h => h.A == station ? h.B : h.A).Order().ToList();
            return !closed.Contains((station, ends[0], ends[1]));
        }
        var done = new HashSet<Hop>();
        // Lines first; what is left after that are rings without any junction.
        foreach (var start in at.Keys.OrderBy(GoesOn).ThenBy(s => stations[s].Id))
            foreach (var first in at[start])
            {
                if (!done.Add(first)) continue;
                var (order, distances, line) = (new List<int> { start }, new List<double> { 0 }, new List<GeoPoint>());
                var wired = true;
                for (var hop = first; ;)
                {
                    var forward = hop.A == order[^1];
                    line.AddRange(forward ? hop.Line : Enumerable.Reverse(hop.Line));
                    order.Add(forward ? hop.B : hop.A);
                    distances.Add(distances[^1] + hop.Length);
                    wired &= hop.Electrified;
                    if (!GoesOn(order[^1]) || order[^1] == start) break;
                    hop = at[order[^1]].First(h => h != hop);
                    if (!done.Add(hop)) break;
                }
                var ids = order.Select(s => stations[s].Id).ToArray();
                yield return new NetworkSection
                {
                    Id = NetworkSection.IdOf(ids),
                    Stations = ids,
                    Distances = distances.Select(d => (int)Math.Round(d)).ToArray(),
                    Line = NetworkSection.Encode(line),
                    Electrified = wired,
                };
            }
    }

    private static double FromLine(GeoPoint place, List<GeoPoint> line) => line.Count == 1
        ? place.DistanceTo(line[0])
        : line.Zip(line.Skip(1), (a, b) => Beside(place, a, b)).Min();

    /// <summary>Metres from a place to a piece of line.</summary>
    internal static double Beside(GeoPoint place, GeoPoint a, GeoPoint b)
    {
        const double degree = 111_195;
        var across = degree * Math.Cos(place.Latitude * Math.PI / 180);
        var (ax, ay) = ((a.Longitude - place.Longitude) * across, (a.Latitude - place.Latitude) * degree);
        var (bx, by) = ((b.Longitude - place.Longitude) * across, (b.Latitude - place.Latitude) * degree);
        var (dx, dy) = (bx - ax, by - ay);
        var t = Math.Clamp(-(ax * dx + ay * dy) / Math.Max(dx * dx + dy * dy, 1e-9), 0, 1);
        return Math.Sqrt(Math.Pow(ax + dx * t, 2) + Math.Pow(ay + dy * t, 2));
    }

    /// <summary>Leaves out points that a straight line replaces well enough (Douglas and Peucker).</summary>
    internal static List<GeoPoint> Simplify(List<GeoPoint> line, double tolerance)
    {
        var keep = new bool[line.Count];
        keep[0] = keep[^1] = true;
        var parts = new Stack<(int, int)>([(0, line.Count - 1)]);
        while (parts.TryPop(out var part))
        {
            var (first, last) = part;
            var (worst, furthest) = (tolerance, -1);
            for (var i = first + 1; i < last; i++)
                if (Beside(line[i], line[first], line[last]) is var off && off > worst) (worst, furthest) = (off, i);
            if (furthest < 0) continue;
            keep[furthest] = true;
            parts.Push((first, furthest));
            parts.Push((furthest, last));
        }
        return line.Where((_, i) => keep[i]).ToList();
    }
}
