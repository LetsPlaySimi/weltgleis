using System.Globalization;
using System.Text.Json;

namespace Weltgleis.Geo;

/// <summary>Asks an Overpass API for OpenStreetMap data.</summary>
public sealed class OverpassClient(Downloader downloader, ServiceAddresses addresses)
{
    /// <summary>
    /// Counts up when a section needs more than before. Those downloaded earlier then get what they lack: up to
    /// <see cref="MapContent"/> it is the map of the railway, after that the land beside it.
    /// </summary>
    public const int SectionContent = 4, MapContent = 2;

    // All distances in metres.
    private const int Tracks = 350, Nodes = 500, Water = 1000, AtTheEnds = 1200, Buildings = 600, Land = 1000, Roads = 300, Platforms = 200;
    private const double LandPiece = 8000; // of the line in one question about the land, because towns are large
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

    /// <summary>The course of a section in pieces short enough for one question about the land each.</summary>
    public static IReadOnlyList<IReadOnlyList<GeoPoint>> LandPieces(NetworkSection section)
    {
        var (pieces, piece, length) = (new List<IReadOnlyList<GeoPoint>>(), new List<GeoPoint> { section.Points[0] }, 0.0);
        foreach (var (from, to) in section.Points.Zip(section.Points.Skip(1)))
        {
            // A straight line may have no points for kilometres.
            var (step, done) = (from.DistanceTo(to), 0.0);
            while (length + step - done > LandPiece)
            {
                done += LandPiece - length;
                var cut = new GeoPoint(from.Latitude + (to.Latitude - from.Latitude) * done / step,
                    from.Longitude + (to.Longitude - from.Longitude) * done / step);
                piece.Add(cut);
                pieces.Add(piece);
                (piece, length) = ([cut], 0);
            }
            piece.Add(to);
            length += step - done;
        }
        pieces.Add(piece);
        return pieces;
    }

    /// <summary>What stands and grows beside a piece of the line: buildings, trees, land use and villages.</summary>
    public Task<string> LandAsync(IReadOnlyList<GeoPoint> piece, CancellationToken cancel)
    {
        var course = Places(RailNetworkBuilder.Simplify([.. piece], Course));
        string Areas(string filter, int reach) =>
            $"way{filter}(around:{reach},{course});relation{filter}[\"type\"=\"multipolygon\"](around:{reach},{course});";
        return AskAsync("(" + Areas("[\"building\"]", Buildings) + Areas("[\"landuse\"]", Land)
            + Areas("[\"natural\"~\"^(wood|scrub|shrubbery|heath|wetland|grassland|fell|beach|sand|dune|shoal|bare_rock|scree|shingle)$\"]", Land)
            + Areas("[\"leisure\"~\"^(park|golf_course|garden|pitch)$\"]", Land)
            + $"way[\"natural\"=\"tree_row\"](around:{Land},{course});node[\"natural\"=\"tree\"](around:{Land},{course});"
            + $"node[\"place\"~\"^(town|village|hamlet)$\"](around:{Land},{course}););out geom qt;", cancel);
    }

    /// <summary>
    /// Roads and platforms beside a piece of the line, and the stations each followed by the country it is in, as an
    /// element of the type "country".
    /// </summary>
    public Task<string> RoadsAsync(IReadOnlyList<GeoPoint> piece, CancellationToken cancel)
    {
        var course = Places(RailNetworkBuilder.Simplify([.. piece], Course));
        string Areas(string filter) => $"way{filter}(around:{Platforms},{course});relation{filter}[\"type\"=\"multipolygon\"](around:{Platforms},{course});";
        return AskAsync($"way[\"highway\"](around:{Roads},{course});out geom qt;("
            + Areas("[\"railway\"=\"platform\"]") + Areas("[\"public_transport\"=\"platform\"][\"train\"=\"yes\"]") + ");out geom qt;"
            + $"node[\"railway\"~\"^(station|halt)$\"](around:{Nodes},{course})->.all;foreach.all->.s(.s out body;.s is_in->.a;"
            + "area.a[\"admin_level\"=\"2\"][\"ISO3166-1\"];convert country ::id=id(),\"ISO3166-1\"=t[\"ISO3166-1\"];out tags;);", cancel);
    }

    private static string Places(IEnumerable<GeoPoint> points) => string.Join(',', points.SelectMany(p => new[] { p.Latitude, p.Longitude })
        .Select(d => d.ToString("0.#####", CultureInfo.InvariantCulture)));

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
