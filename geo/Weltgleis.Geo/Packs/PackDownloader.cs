using System.Text.Json;

namespace Weltgleis.Geo.Packs;

/// <summary>
/// Brings the packs for a line onto this computer and keeps them up to date. They come straight from a release on
/// GitHub, which costs nothing and has no limit on traffic.
/// </summary>
public sealed class PackDownloader(PackStore store, ServiceAddresses addresses, HttpMessageHandler? handler = null) : IDisposable
{
    private const int LargestIndex = 50_000_000; // bytes
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(6);
    // Opening a route and a download in the background may want the same pack.
    private static readonly SemaphoreSlim OneAtATime = new(1);
    private readonly Downloader _downloader = new(handler);

    public void Dispose() => _downloader.Dispose();

    /// <summary>Loads the list of packs. Without a connection the last one stays.</summary>
    /// <returns>Whether it is up to date now.</returns>
    public async Task<bool> RefreshAsync(CancellationToken cancel)
    {
        if (await _downloader.TryReadAsync(addresses.Packs + PackIndex.FileName, LargestIndex, Patience, cancel) is not { } bytes) return false;
        PackIndex index;
        try
        {
            index = PackIndex.FromJson(System.Text.Encoding.UTF8.GetString(bytes));
        }
        catch (JsonException)
        {
            return false;
        }
        store.Index = index;
        // What was taken off the list is not shown any longer, for example because somebody had no right to publish it.
        foreach (var gone in store.Installed().Where(i => index.Packs.All(p => p.Id != i.Id))) store.Remove(gone.Id);
        return true;
    }

    /// <summary>The packs for some lines that are missing or out of date. Those that are switched off do not count.</summary>
    public IReadOnlyList<PackEntry> Missing(IReadOnlyList<IEnumerable<GeoPoint>> lines)
    {
        var there = store.Installed().ToDictionary(e => e.Id, e => e.Hash);
        var off = store.Settings.Off;
        return store.Index.Packs.Where(p => p.IsKnownFormat && !off.Contains(p.Id) && there.GetValueOrDefault(p.Id) != p.Hash
            && PackStore.Touches(p, lines)).ToList();
    }

    public async Task DownloadAsync(IReadOnlyList<PackEntry> packs, IProgress<BuildProgress> progress, CancellationToken cancel)
    {
        for (var i = 0; i < packs.Count; i++)
        {
            var pack = packs[i];
            progress.Report(new($"Scenery: {pack.Name} ({i + 1} of {packs.Count})", (double)i / packs.Count, _downloader.Received));
            var archive = store.ArchiveOf(pack);
            await OneAtATime.WaitAsync(cancel);
            try
            {
                if (store.Installed().Any(p => p.Id == pack.Id && p.Hash == pack.Hash)) continue;
                await _downloader.FetchAsync(addresses.Packs + pack.File, archive, cancel);
                await Task.Run(() => store.Install(pack, archive), cancel);
            }
            catch (Exception e) when (e is InvalidDataException or IOException)
            {
                throw new DownloadException($"{pack.Name} is damaged: {e.Message}", null, e);
            }
            finally
            {
                File.Delete(archive);
                OneAtATime.Release();
            }
        }
        progress.Report(new("Ready", 1, _downloader.Received));
    }
}
