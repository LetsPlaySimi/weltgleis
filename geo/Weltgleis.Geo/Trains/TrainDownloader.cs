using System.Text;
using System.Text.Json;

namespace Weltgleis.Geo.Trains;

/// <summary>Brings the vehicles that the player has chosen onto this computer and keeps them up to date.</summary>
public sealed class TrainDownloader(TrainStore store, ServiceAddresses addresses, HttpMessageHandler? handler = null) : IDisposable
{
    private const int LargestIndex = 50_000_000; // bytes
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(6);
    private readonly Downloader _downloader = new(handler);

    public void Dispose() => _downloader.Dispose();

    /// <summary>Loads the list of vehicles. Without a connection the last one stays.</summary>
    /// <returns>Whether it is up to date now.</returns>
    public async Task<bool> RefreshAsync(CancellationToken cancel)
    {
        if (await _downloader.TryReadAsync(addresses.Trains + TrainIndex.FileName, LargestIndex, Patience, cancel) is not { } bytes) return false;
        TrainIndex index;
        try
        {
            index = TrainIndex.FromJson(Encoding.UTF8.GetString(bytes));
        }
        catch (JsonException)
        {
            return false;
        }
        store.Index = index;
        // What was taken off the list goes, for example because somebody had no right to publish it.
        foreach (var (vehicle, livery) in store.Liveries())
            if (!index.Vehicles.Any(v => v.Id == vehicle && v.Liveries.Any(l => l.Id == livery))) store.Remove(vehicle, livery);
        return true;
    }

    /// <summary>What is on this computer in an older version.</summary>
    public IReadOnlyList<(VehicleEntry Vehicle, LiveryEntry Livery)> Outdated() => store.Index.Vehicles.Where(v => v.IsKnownFormat)
        .SelectMany(v => v.Liveries.Where(l => store.Has(v.Id, l.Id)).Select(l => (v, l))).Where(p => Missing(p.v, p.l).Any()).ToList();

    /// <summary>Downloads liveries together with their vehicles, as far as they are not there yet.</summary>
    public async Task DownloadAsync(IReadOnlyList<(VehicleEntry Vehicle, LiveryEntry Livery)> wanted, IProgress<BuildProgress> progress, CancellationToken cancel)
    {
        for (var i = 0; i < wanted.Count; i++)
        {
            var (vehicle, livery) = wanted[i];
            progress.Report(new($"{vehicle.Name}, {livery.Name} ({i + 1} of {wanted.Count})", (double)i / wanted.Count, _downloader.Received));
            // The vehicle first: a livery without it would be of no use.
            foreach (var (key, file, hash) in Missing(vehicle, livery).ToList())
            {
                var archive = store.ArchiveOf(file);
                try
                {
                    await _downloader.FetchAsync(addresses.Trains + file, archive, cancel);
                    await Task.Run(() => store.Install(key, hash, archive), cancel);
                }
                catch (Exception e) when (e is InvalidDataException or IOException)
                {
                    throw new DownloadException($"{vehicle.Name} is damaged: {e.Message}", null, e);
                }
                finally
                {
                    File.Delete(archive);
                }
            }
        }
        progress.Report(new("Ready", 1, _downloader.Received));
    }

    private IEnumerable<(string Key, string File, string Hash)> Missing(VehicleEntry vehicle, LiveryEntry livery) =>
        new[] { (vehicle.Id, vehicle.File, vehicle.Hash), (TrainArchive.KeyOf(vehicle.Id, livery.Id), livery.File, livery.Hash) }
            .Where(p => store.HashOf(p.Item1) != p.Item3);
}
