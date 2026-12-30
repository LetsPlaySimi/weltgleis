using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;

namespace Weltgleis.Geo;

/// <summary>
/// The pictures of the world map, kept on disk. Follows https://operations.osmfoundation.org/policies/tiles/: only
/// what somebody looks at is fetched, never in advance; a tile is asked for again only after it has expired, and
/// then with a conditional request.
/// </summary>
public sealed class MapTiles : IDisposable
{
    public const int Size = 256, MaxZoom = 19;
    public const string Attribution = "© OpenStreetMap contributors";
    public const string AttributionLink = "https://www.openstreetmap.org/copyright";
    private static readonly TimeSpan Shortest = TimeSpan.FromDays(7);
    private static readonly TimeSpan AfterFailure = TimeSpan.FromSeconds(30);

    private readonly string _folder, _address;
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _slots = new(2);
    private readonly ConcurrentDictionary<(int, int, int), DateTime> _failed = [];

    public MapTiles(string folder, string address, HttpMessageHandler? handler = null)
    {
        (_folder, _address) = (folder, address);
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.Timeout = TimeSpan.FromSeconds(30);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd(Downloader.UserAgent);
        _http.DefaultRequestVersion = HttpVersion.Version20;
    }

    public void Dispose() => _http.Dispose();

    /// <summary>The PNG of a tile, or null if it cannot be had now.</summary>
    /// <param name="wanted">Asked again when it is the tile's turn: the map may have moved on.</param>
    public async Task<byte[]?> GetAsync(int zoom, int x, int y, Func<bool> wanted, CancellationToken cancel)
    {
        var file = Path.Combine(_folder, zoom.ToString(CultureInfo.InvariantCulture),
            x.ToString(CultureInfo.InvariantCulture), y.ToString(CultureInfo.InvariantCulture) + ".png");
        // The time stamp of the file is when it expires.
        var stored = File.Exists(file) ? await File.ReadAllBytesAsync(file, cancel) : null;
        if (stored is not null && File.GetLastWriteTimeUtc(file) > DateTime.UtcNow) return stored;
        if (_failed.TryGetValue((zoom, x, y), out var again) && DateTime.UtcNow < again) return stored;

        await _slots.WaitAsync(cancel);
        try
        {
            if (!wanted()) return stored;
            using var request = new HttpRequestMessage(HttpMethod.Get, _address
                .Replace("{z}", zoom.ToString(CultureInfo.InvariantCulture))
                .Replace("{x}", x.ToString(CultureInfo.InvariantCulture))
                .Replace("{y}", y.ToString(CultureInfo.InvariantCulture)));
            request.VersionPolicy = HttpVersionPolicy.RequestVersionOrLower;
            var mark = file + ".etag";
            if (stored is not null && File.Exists(mark)
                && EntityTagHeaderValue.TryParse(await File.ReadAllTextAsync(mark, cancel), out var known))
                request.Headers.IfNoneMatch.Add(known);
            using var response = await _http.SendAsync(request, cancel);
            if (response.StatusCode != HttpStatusCode.NotModified)
            {
                response.EnsureSuccessStatusCode();
                stored = await response.Content.ReadAsByteArrayAsync(cancel);
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                await File.WriteAllBytesAsync(file + ".part", stored, cancel);
                File.Move(file + ".part", file, overwrite: true);
                if (response.Headers.ETag is { } tag) await File.WriteAllTextAsync(mark, tag.ToString(), cancel);
            }
            var age = response.Headers.CacheControl?.MaxAge ?? TimeSpan.Zero;
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow + (age > Shortest ? age : Shortest));
            return stored;
        }
        catch (Exception e) when (e is HttpRequestException or IOException || e is OperationCanceledException && !cancel.IsCancellationRequested)
        {
            _failed[(zoom, x, y)] = DateTime.UtcNow + AfterFailure;
            return stored;
        }
        finally
        {
            _slots.Release();
        }
    }
}
