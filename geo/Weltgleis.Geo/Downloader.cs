using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;

namespace Weltgleis.Geo;

/// <summary>A download failed for a reason worth telling the player.</summary>
public sealed class DownloadException(string message, HttpStatusCode? status = null, Exception? inner = null)
    : Exception(message, inner)
{
    public HttpStatusCode? Status { get; } = status;
}

/// <summary>
/// Fetches files politely: one after the other, naming itself, waiting when a server asks for it. A file appears
/// under its name only when it is complete; an interrupted one is continued where it stopped.
/// </summary>
public sealed class Downloader : IDisposable
{
    /// <summary>The services ask every application for a name of its own.</summary>
    public const string UserAgent = "Weltgleis/0.1";
    private const int Attempts = 6;
    private const long Reserve = 500_000_000; // bytes that stay free on the disk
    private static readonly TimeSpan Stalled = TimeSpan.FromSeconds(60);

    private readonly HttpClient _http;
    private readonly Func<TimeSpan, CancellationToken, Task> _wait;

    public Downloader(HttpMessageHandler? handler = null, Func<TimeSpan, CancellationToken, Task>? wait = null)
    {
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        // Overpass may think for minutes before it answers. Stalled transfers are caught separately.
        _http.Timeout = TimeSpan.FromMinutes(5);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
        _wait = wait ?? Task.Delay;
    }

    /// <summary>All bytes received since the start.</summary>
    public long Received { get; private set; }

    public void Dispose() => _http.Dispose();

    /// <summary>Downloads to a file. Does nothing if it is already there.</summary>
    public Task FetchAsync(string address, string file, CancellationToken cancel) =>
        File.Exists(file) ? Task.CompletedTask : Persist(() => Continue(address, file, cancel), address, cancel);

    /// <summary>Reads something small in one attempt, for when it is better to go on without it than to wait.</summary>
    /// <returns>Null if that did not work in time.</returns>
    public async Task<byte[]?> TryReadAsync(string address, int largest, TimeSpan patience, CancellationToken cancel)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(patience);
        try
        {
            using var response = await _http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > largest) return null;
            await using var source = await response.Content.ReadAsStreamAsync(limit.Token);
            using var target = new MemoryStream();
            var buffer = new byte[81920];
            for (int count; (count = await source.ReadAsync(buffer, limit.Token)) > 0;)
            {
                if (target.Length + count > largest) return null;
                target.Write(buffer, 0, count);
            }
            Received += target.Length;
            return target.ToArray();
        }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException && !cancel.IsCancellationRequested)
        {
            return null;
        }
    }

    /// <summary>
    /// Sends a form and returns the answer, which must be JSON. Overloaded servers send a web page instead; then the
    /// next address gets its turn.
    /// </summary>
    public async Task<string> PostAsync(IReadOnlyList<string> addresses, Dictionary<string, string> form, CancellationToken cancel)
    {
        var (answer, turn) = ("", 0);
        await Persist(async () =>
        {
            var address = addresses[turn++ % addresses.Count];
            using var request = new HttpRequestMessage(HttpMethod.Post, address) { Content = new FormUrlEncodedContent(form) };
            // Map data shrinks to a seventh.
            request.Headers.AcceptEncoding.ParseAdd("gzip");
            using var response = await _http.SendAsync(request, cancel);
            Check(response, address);
            var body = await response.Content.ReadAsByteArrayAsync(cancel);
            Received += body.Length;
            Stream text = new MemoryStream(body);
            if (response.Content.Headers.ContentEncoding.Contains("gzip")) text = new GZipStream(text, CompressionMode.Decompress);
            using (var reader = new StreamReader(text)) answer = await reader.ReadToEndAsync(cancel);
            if (!answer.AsSpan().TrimStart().StartsWith("{")) throw new BusyException(response.StatusCode, null);
        }, addresses[0], cancel);
        return answer;
    }

    private async Task Persist(Func<Task> attempt, string address, CancellationToken cancel)
    {
        for (var i = 1; ; i++)
        {
            TimeSpan pause;
            try
            {
                await attempt();
                return;
            }
            catch (BusyException e) when (i < Attempts)
            {
                pause = e.RetryAfter ?? TimeSpan.FromSeconds(15 * i);
            }
            catch (BusyException e)
            {
                throw new DownloadException($"{Host(address)} is busy. Please try again later.", e.Status, e);
            }
            catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException
                && !cancel.IsCancellationRequested && !IsDiskFull(e))
            {
                if (i == Attempts) throw new DownloadException($"No connection to {Host(address)}.", null, e);
                pause = TimeSpan.FromSeconds(2 * i);
            }
            await _wait(pause, cancel);
        }
    }

    private async Task Continue(string address, string file, CancellationToken cancel)
    {
        var (part, mark) = (file + ".part", file + ".etag");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var have = File.Exists(part) && File.Exists(mark) ? new FileInfo(part).Length : 0;

        using var request = new HttpRequestMessage(HttpMethod.Get, address);
        if (have > 0 && EntityTagHeaderValue.TryParse(await File.ReadAllTextAsync(mark, cancel), out var known))
        {
            // The rest is only sent if the file on the server is still the same.
            request.Headers.Range = new RangeHeaderValue(have, null);
            request.Headers.IfRange = new RangeConditionHeaderValue(known);
        }
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel);
        if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
        {
            File.Delete(part);
            throw new IOException("The partial download does not fit.");
        }
        Check(response, address);

        var continued = response.StatusCode == HttpStatusCode.PartialContent;
        if (!continued) have = 0;
        var length = response.Content.Headers.ContentLength;
        EnsureSpace(file, length ?? 0);
        if (response.Headers.ETag is { IsWeak: false } tag) await File.WriteAllTextAsync(mark, tag.ToString(), cancel);
        else File.Delete(mark);

        await using (var target = new FileStream(part, continued ? FileMode.Append : FileMode.Create))
        {
            await using var source = await response.Content.ReadAsStreamAsync(cancel);
            using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            var buffer = new byte[81920];
            while (true)
            {
                stall.CancelAfter(Stalled);
                var count = await source.ReadAsync(buffer, stall.Token);
                if (count == 0) break;
                await target.WriteAsync(buffer.AsMemory(0, count), cancel);
                Received += count;
            }
            if (length is { } expected && target.Length != have + expected)
                throw new IOException("The connection ended early.");
        }
        File.Move(part, file, overwrite: true);
        File.Delete(mark);
    }

    private static void Check(HttpResponseMessage response, string address)
    {
        if (response.IsSuccessStatusCode) return;
        if (response.StatusCode is HttpStatusCode.TooManyRequests or >= HttpStatusCode.InternalServerError)
        {
            var retry = response.Headers.RetryAfter;
            var pause = retry?.Delta ?? (retry?.Date is { } date ? date - DateTimeOffset.UtcNow : null);
            // Nobody waits longer than two minutes in front of a progress bar.
            throw new BusyException(response.StatusCode,
                pause is { } p ? TimeSpan.FromSeconds(Math.Clamp(p.TotalSeconds, 1, 120)) : null);
        }
        throw new DownloadException($"{Host(address)} answered {(int)response.StatusCode}.", response.StatusCode);
    }

    private static void EnsureSpace(string file, long needed)
    {
        if (FreeSpace(file) is { } free && free < needed + Reserve)
            throw new DownloadException($"Not enough disk space: {free / 1_000_000} MB free.");
    }

    /// <summary>Free bytes on the disk of a file or folder, or null if the system does not say.</summary>
    public static long? FreeSpace(string path)
    {
        try
        {
            return new DriveInfo(OperatingSystem.IsWindows() ? Path.GetPathRoot(Path.GetFullPath(path))!
                : Directory.Exists(path) ? path : Path.GetDirectoryName(Path.GetFullPath(path))!).AvailableFreeSpace;
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // ENOSPC and ERROR_DISK_FULL; trying again does not help.
    private static bool IsDiskFull(Exception e) => e is IOException && (e.HResult & 0xFFFF) is 28 or 112;

    private static string Host(string address) => new Uri(address).Host;

    private sealed class BusyException(HttpStatusCode status, TimeSpan? retryAfter) : Exception($"HTTP {(int)status}")
    {
        public HttpStatusCode Status { get; } = status;
        public TimeSpan? RetryAfter { get; } = retryAfter;
    }
}
