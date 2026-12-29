using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Weltgleis.Geo;

/// <summary>Asks an Overpass API for OpenStreetMap data and keeps the answers for a week.</summary>
public sealed class OverpassClient(Downloader downloader, string address, string folder)
{
    private static readonly TimeSpan Fresh = TimeSpan.FromDays(7);

    /// <summary>The railways in an area with everything the import understands.</summary>
    public Task<string> RailwaysAsync(GeoBox box, CancellationToken cancel) => AskAsync(
        $"(way[\"railway\"=\"rail\"]({Area(box)});node[\"railway\"~\"^(signal|station|halt|switch)$\"]({Area(box)}););out body geom;",
        cancel);

    /// <summary>Rivers and lakes that are drawn as areas.</summary>
    public Task<string> WaterAsync(GeoBox box, CancellationToken cancel) => AskAsync(
        $"(way[\"natural\"=\"water\"]({Area(box)});relation[\"natural\"=\"water\"]({Area(box)}););out geom;", cancel);

    private async Task<string> AskAsync(string query, CancellationToken cancel)
    {
        query = "[out:json][timeout:180];" + query;
        var name = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(query)))[..24].ToLowerInvariant();
        var file = Path.Combine(folder, name + ".json");
        if (File.Exists(file) && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < Fresh)
            return await File.ReadAllTextAsync(file, cancel);

        var answer = await downloader.PostAsync(address, new() { ["data"] = query }, cancel);
        // Overpass reports a query that ran out of time or memory inside a successful but incomplete answer.
        try
        {
            using var document = JsonDocument.Parse(answer);
            if (document.RootElement.TryGetProperty("remark", out var remark)
                && remark.GetString() is { } text && text.Contains("error", StringComparison.OrdinalIgnoreCase))
                throw new DownloadException("The map server could not finish. Try a shorter route or try again later.");
            if (!document.RootElement.TryGetProperty("elements", out _)) throw new JsonException("no elements");
        }
        catch (JsonException e)
        {
            throw new DownloadException("The map server sent an unreadable answer.", null, e);
        }
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(file + ".part", answer, cancel);
        File.Move(file + ".part", file, overwrite: true);
        return answer;
    }

    // Rounded outwards, so that choosing nearly the same places again finds the stored answer.
    private static string Area(GeoBox box) => string.Join(',', new[]
    {
        Math.Floor(box.South * 100) / 100, Math.Floor(box.West * 100) / 100,
        Math.Ceiling(box.North * 100) / 100, Math.Ceiling(box.East * 100) / 100,
    }.Select(d => d.ToString("0.00", CultureInfo.InvariantCulture)));
}
