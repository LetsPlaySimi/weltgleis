using System.Net;
using Weltgleis.Core.Network;

namespace Weltgleis.Geo;

/// <summary>Chooses the best terrain model for a route and downloads what it needs of it.</summary>
public sealed class ElevationStore(Downloader downloader, ServiceAddresses addresses, string folder)
{
    private const double Enough = 0.98; // share of the track that a detailed model must know

    /// <param name="track">The network that needs heights.</param>
    /// <param name="margin">Metres of landscape beside the tracks.</param>
    /// <param name="planned">Told which files, relative to the folder, the choice needs, before they are fetched.</param>
    /// <param name="progress">Files that are there and files needed.</param>
    public async Task<IElevation> PrepareAsync(NetworkData track, double margin, Action<string[]> planned,
        Action<int, int> progress, CancellationToken cancel)
    {
        var area = HeightImporter.Area(track, margin).ToList();
        var nodes = track.Nodes
            .Select(n => Projection.ToGeo(track.OriginLatitude, track.OriginLongitude, new Point(n.X, n.Z))).ToList();
        return await DetailedAsync(area, nodes, planned, progress, cancel) ?? await WorldwideAsync(area, planned, progress, cancel);
    }

    private async Task<IElevation?> DetailedAsync(List<GeoPoint> area, List<GeoPoint> nodes, Action<string[]> planned,
        Action<int, int> progress, CancellationToken cancel)
    {
        var parts = new List<(DemTiles Tiles, List<(int, int)> Wanted)>();
        foreach (var source in DemSource.All.Where(s => nodes.Any(s.Bounds.Contains)))
        {
            var tiles = new DemTiles(Path.Combine(folder, source.Id), source);
            var there = await tiles.ListAsync(downloader, cancel);
            var wanted = area.Where(source.Bounds.Contains).Select(p => DemTiles.TileAt(p.Latitude, p.Longitude))
                .Distinct().Where(there.Contains).ToList();
            if (wanted.Count > 0) parts.Add((tiles, wanted));
        }
        // Mixing with the coarse model would put steps of several metres into the line, so it is all or nothing.
        var covered = parts.SelectMany(p => p.Wanted).ToHashSet();
        if (nodes.Count(n => covered.Contains(DemTiles.TileAt(n.Latitude, n.Longitude))) < Enough * nodes.Count) return null;

        planned(parts.SelectMany(p => p.Wanted.Select(t => $"{p.Tiles.Source.Id}/{p.Tiles.FileOf(t)}")).ToArray());
        var (done, total) = (0, parts.Sum(p => p.Wanted.Count));
        foreach (var (tiles, wanted) in parts)
            foreach (var tile in wanted)
            {
                progress(done++, total);
                await tiles.FetchAsync(downloader, tile, cancel);
            }
        progress(total, total);
        var result = new CombinedElevation(parts.Select(p => (IElevation)p.Tiles).ToList());
        // Tiles on a state border are only half filled.
        return nodes.Count(n => result.Height(n.Latitude, n.Longitude) is not null) < Enough * nodes.Count ? null : result;
    }

    private async Task<IElevation> WorldwideAsync(List<GeoPoint> area, Action<string[]> planned, Action<int, int> progress,
        CancellationToken cancel)
    {
        var own = Path.Combine(folder, "glo30");
        var names = area.Select(p => Glo30Tiles.NameOf(p.Latitude, p.Longitude)).Distinct().ToList();
        planned(names.Select(n => $"glo30/{n}.tif").ToArray());
        for (var i = 0; i < names.Count; i++)
        {
            progress(i, names.Count);
            try
            {
                await downloader.FetchAsync($"{addresses.Glo30}{names[i]}/{names[i]}.tif", Path.Combine(own, names[i] + ".tif"), cancel);
            }
            catch (DownloadException e) when (e.Status == HttpStatusCode.NotFound)
            {
                // Open sea has no tiles.
            }
        }
        progress(names.Count, names.Count);
        return new Glo30Tiles(own);
    }
}
