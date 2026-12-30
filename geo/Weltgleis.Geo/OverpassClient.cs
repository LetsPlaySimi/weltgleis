using System.Globalization;
using System.Text.Json;

namespace Weltgleis.Geo;

/// <summary>Asks an Overpass API for OpenStreetMap data.</summary>
public sealed class OverpassClient(Downloader downloader, ServiceAddresses addresses)
{
    /// <summary>Counts up when a section needs more than before. Those downloaded earlier are then fetched again.</summary>
    public const int SectionContent = 2;

    // All distances in metres.
    private const int Tracks = 350, Nodes = 500, Water = 1000, AtTheEnds = 1200;
    private const double Course = 60; // so far the course in a question may be off, to keep it short

    /// <summary>
    /// The stations and running lines of an area, for the overview. Ways without "usage" count as well: outside
    /// central Europe few have it.
    /// </summary>
    public Task<string> OverviewAsync(GeoBox box, CancellationToken cancel) => AskAsync(
        $"(way[\"railway\"=\"rail\"][!\"service\"][\"usage\"!~\"^(industrial|military|tourism|test|scientific)$\"]({Area(box)});"
        + $"node[\"railway\"~\"^(station|halt)$\"]({Area(box)}););out body geom;", cancel);

    /// <summary>
    /// Everything that routes over a section need: the tracks with switches, signals and stations, level
    /// crossings with their roads, rivers and lakes that are drawn as areas, and the shore of the sea.
    /// </summary>
    public Task<string> SectionAsync(NetworkSection section, CancellationToken cancel)
    {
        static string Places(IEnumerable<GeoPoint> points) => string.Join(',', points.SelectMany(p => new[] { p.Latitude, p.Longitude })
            .Select(d => d.ToString("0.#####", CultureInfo.InvariantCulture)));
        var course = Places(RailNetworkBuilder.Simplify([.. section.Points], Course));
        var ends = new[] { Places([section.Points[0]]), Places([section.Points[^1]]) };
        const string track = "way[\"railway\"=\"rail\"]", node = "node[\"railway\"~\"^(signal|station|halt|switch|level_crossing|crossing)$\"]";
        return AskAsync($"({track}(around:{Tracks},{course});{node}(around:{Nodes},{course});"
            + string.Concat(ends.Select(e => $"{track}(around:{AtTheEnds},{e});{node}(around:{AtTheEnds},{e});"))
            + $");out body geom;node[\"railway\"~\"^(level_)?crossing$\"](around:{Nodes},{course})->.c;way(bn.c)[\"highway\"];out body geom;"
            + $"(way[\"natural\"=\"water\"](around:{Water},{course});relation[\"natural\"=\"water\"](around:{Water},{course});"
            + $"way[\"natural\"=\"coastline\"](around:{Water},{course}););out geom;",
            cancel);
    }

    private async Task<string> AskAsync(string query, CancellationToken cancel)
    {
        var answer = await downloader.PostAsync([addresses.Overpass, addresses.OverpassSpare], new() { ["data"] = "[out:json][timeout:180];" + query }, cancel);
        // Overpass reports a query that ran out of time or memory inside a successful but incomplete answer.
        try
        {
            using var document = JsonDocument.Parse(answer);
            if (document.RootElement.TryGetProperty("remark", out var remark)
                && remark.GetString() is { } text && text.Contains("error", StringComparison.OrdinalIgnoreCase))
                throw new DownloadException("The map server could not finish. Please try again later.");
            if (!document.RootElement.TryGetProperty("elements", out _)) throw new JsonException("no elements");
        }
        catch (JsonException e)
        {
            throw new DownloadException("The map server sent an unreadable answer.", null, e);
        }
        return answer;
    }

    private static string Area(GeoBox box) => string.Join(',', new[] { box.South, box.West, box.North, box.East }
        .Select(d => d.ToString("0.###", CultureInfo.InvariantCulture)));
}
