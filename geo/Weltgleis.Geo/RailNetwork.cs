using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Weltgleis.Core;
using System.Text.Json.Serialization;

namespace Weltgleis.Geo;

/// <summary>A station of the overview map, with its OpenStreetMap node number.</summary>
public sealed record NetworkStation(long Id, string Name, double Latitude, double Longitude)
{
    [JsonIgnore]
    public GeoPoint At => new(Latitude, Longitude);
}

/// <summary>
/// A piece of the railway network from one junction station (or terminus) to the next. This is what the player
/// downloads.
/// </summary>
public sealed record NetworkSection
{
    /// <summary>Made of the stations, so it stays the same when the map is made again.</summary>
    public required string Id { get; init; }
    /// <summary>All stations in order, including both ends.</summary>
    public required long[] Stations { get; init; }
    /// <summary>Metres along the track from the first station to each one.</summary>
    public required int[] Distances { get; init; }
    /// <summary>The course in 1/100000 degree: latitude and longitude, each as the difference to the point before.</summary>
    public required int[] Line { get; init; }
    public bool Electrified { get; init; }

    private GeoPoint[]? _points;

    [JsonIgnore]
    public double Length => Distances[^1];

    [JsonIgnore]
    public IReadOnlyList<GeoPoint> Points => _points ??= Decode(Line);

    public static int[] Encode(IReadOnlyList<GeoPoint> points)
    {
        var line = new int[points.Count * 2];
        var (lat, lon) = (0, 0);
        for (var i = 0; i < points.Count; i++)
        {
            var (a, b) = ((int)Math.Round(points[i].Latitude * 1e5), (int)Math.Round(points[i].Longitude * 1e5));
            (line[2 * i], line[2 * i + 1], lat, lon) = (a - lat, b - lon, a, b);
        }
        return line;
    }

    private static GeoPoint[] Decode(int[] line)
    {
        var points = new GeoPoint[line.Length / 2];
        var (lat, lon) = (0, 0);
        for (var i = 0; i < points.Length; i++)
        {
            (lat, lon) = (lat + line[2 * i], lon + line[2 * i + 1]);
            points[i] = new GeoPoint(lat / 1e5, lon / 1e5);
        }
        return points;
    }

    public static string IdOf(IReadOnlyList<long> stations)
    {
        var text = string.Join(',', stations[0] <= stations[^1] ? stations : stations.Reverse());
        return "s-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16].ToLowerInvariant();
    }
}

/// <summary>The stations and sections of a part of the world: an overview, not enough to drive on.</summary>
public sealed record RailNetwork
{
    public const int CurrentFormat = 1;

    public int Format { get; init; } = CurrentFormat;
    public string Attribution { get; init; } = "© OpenStreetMap contributors (ODbL)";
    /// <summary>The day of the map data.</summary>
    public string Date { get; init; } = "";
    public required NetworkStation[] Stations { get; init; }
    public required NetworkSection[] Sections { get; init; }
    /// <summary>
    /// Where a train would have to change direction: each entry is a station and two of its neighbours, the smaller
    /// position first, between which no train can run through.
    /// </summary>
    public long[][] Reversals { get; init; } = [];

    private static readonly JsonSerializerOptions Options = new() { TypeInfoResolver = GeoJson.Default, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public static RailNetwork Read(Stream zipped)
    {
        using var stream = new GZipStream(zipped, CompressionMode.Decompress, leaveOpen: true);
        var network = JsonSerializer.Deserialize(stream, Options.Of<RailNetwork>()) ?? throw new InvalidDataException("Empty railway map.");
        return network.Format == CurrentFormat ? network : throw new InvalidDataException($"Unsupported railway map format {network.Format}.");
    }

    public void Write(Stream target)
    {
        using var stream = new GZipStream(target, CompressionLevel.SmallestSize, leaveOpen: true);
        JsonSerializer.Serialize(stream, this, Options.Of<RailNetwork>());
    }

    /// <summary>Several maps as one. Where they overlap, the first one counts.</summary>
    public static RailNetwork Combine(IEnumerable<RailNetwork> parts)
    {
        var list = parts.ToList();
        return new RailNetwork
        {
            Date = list.Select(p => p.Date).FirstOrDefault() ?? "",
            Stations = list.SelectMany(p => p.Stations).DistinctBy(s => s.Id).ToArray(),
            Sections = list.SelectMany(p => p.Sections).DistinctBy(s => s.Id).ToArray(),
            Reversals = list.SelectMany(p => p.Reversals).DistinctBy(r => (r[0], r[1], r[2])).ToArray(),
        };
    }

    /// <summary>
    /// The sections of the shortest way that calls at the stations in this order, or null if there is none.
    /// </summary>
    /// <param name="reversing">Whether trains may change direction. The game cannot do that yet.</param>
    public IReadOnlyList<NetworkSection>? Connect(IReadOnlyList<long> stops, bool reversing = false)
    {
        var links = new Dictionary<long, List<(long To, double Length, NetworkSection Section)>>();
        foreach (var section in Sections)
            for (var i = 1; i < section.Stations.Length; i++)
            {
                var (a, b, length) = (section.Stations[i - 1], section.Stations[i], section.Distances[i] - section.Distances[i - 1]);
                foreach (var (from, to) in new[] { (a, b), (b, a) })
                {
                    if (!links.TryGetValue(from, out var list)) links[from] = list = [];
                    list.Add((to, length, section));
                }
            }
        var closed = Reversals.SelectMany(r => new[] { (r[0], r[1], r[2]), (r[0], r[2], r[1]) }).ToHashSet();

        // A state is where the train came from (0 at the start), where it is, and how many of the stops it has seen.
        var start = (From: 0L, At: stops[0], Stop: 1);
        var best = new Dictionary<(long, long, int), double> { [start] = 0 };
        var before = new Dictionary<(long, long, int), ((long From, long At, int Stop) State, NetworkSection Section)>();
        var queue = new PriorityQueue<(long From, long At, int Stop), double>([(start, 0)]);
        while (queue.TryDequeue(out var state, out var cost))
        {
            if (cost > best[state]) continue;
            if (state.Stop == stops.Count)
            {
                var way = new List<NetworkSection>();
                for (var at = state; before.TryGetValue(at, out var step); at = step.State) way.Add(step.Section);
                return Enumerable.Reverse(way).Distinct().ToList();
            }
            foreach (var (to, length, section) in links.GetValueOrDefault(state.At) ?? [])
            {
                if (!reversing && state.From != 0 && (to == state.From || closed.Contains((state.At, state.From, to)))) continue;
                var next = (state.At, to, to == stops[state.Stop] ? state.Stop + 1 : state.Stop);
                if (best.TryGetValue(next, out var known) && known <= cost + length) continue;
                best[next] = cost + length;
                before[next] = (state, section);
                queue.Enqueue(next, cost + length);
            }
        }
        return null;
    }
}
