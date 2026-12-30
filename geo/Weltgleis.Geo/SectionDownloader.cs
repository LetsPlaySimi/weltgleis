using Weltgleis.Core.Network;

namespace Weltgleis.Geo;

/// <summary>
/// Downloads everything that routes over some sections need: tracks, signals, stations, water, land use, buildings and heights. What is
/// there already is not fetched again, so an interrupted run continues where it stopped.
/// </summary>
public sealed class SectionDownloader(SectionStore store, ServiceAddresses addresses, HttpMessageHandler? handler = null)
{
    // Rough sizes for the guess before a download, in megabytes.
    private const double DetailedPerKilometre = 7, WorldwidePerTile = 40, MapPerKilometre = 0.25;

    /// <summary>About how many bytes a section will take. Height tiles that are there already count as well.</summary>
    public static double Estimate(NetworkSection section)
    {
        var middle = section.Points[section.Points.Count / 2];
        var detailed = DemSource.All.Any(s => s.Bounds.Contains(middle));
        var km = section.Length / 1000;
        return 1e6 * (km * MapPerKilometre + (detailed ? km * DetailedPerKilometre
            : WorldwidePerTile * section.Points.Select(p => Glo30Tiles.NameOf(p.Latitude, p.Longitude)).Distinct().Count()));
    }

    /// <summary>Remembers sections as wanted. They stay on the list until they are complete or deleted.</summary>
    public void Want(IEnumerable<NetworkSection> sections, RailNetwork network)
    {
        var there = store.List().Select(i => i.Section.Id).ToHashSet();
        foreach (var section in sections.Where(s => !there.Contains(s.Id)))
            store.Save(new SectionInfo
            {
                Section = section,
                Stations = network.Stations.Where(s => section.Stations.Contains(s.Id)).ToArray(),
                Reversals = network.Reversals.Where(r => section.Stations.Contains(r[0])).ToArray(),
            });
    }

    /// <summary>Completes all sections that are wanted, and brings those up to date that are from before an extension.</summary>
    public async Task DownloadAsync(IProgress<BuildProgress> progress, CancellationToken cancel)
    {
        using var downloader = new Downloader(handler);
        var overpass = new OverpassClient(downloader, addresses);
        var wanted = store.List().Where(i => !i.Complete || i.Outdated).ToList();
        var (total, before) = (wanted.Sum(i => i.Section.Length + 1), 0.0);
        for (var i = 0; i < wanted.Count; i++)
        {
            var info = wanted[i];
            var share = (info.Section.Length + 1) / total;
            void Report(string stage, double fraction) => progress.Report(
                new($"{info.Name} ({i + 1} of {wanted.Count})\n{stage}", (before + share * fraction), downloader.Received));

            Report("Tracks, signals and water", 0.02);
            if (!store.HasMap(info.Section.Id) || info.Content < OverpassClient.MapContent)
            {
                store.SaveMap(info.Section.Id, await overpass.SectionAsync(info.Section, cancel));
                store.Save(info = info with { Content = OverpassClient.MapContent });
            }
            if (info.Content < OverpassClient.SectionContent)
            {
                var pieces = OverpassClient.LandPieces(info.Section);
                for (var piece = 0; piece < pieces.Count; piece++)
                    foreach (var kind in SectionStore.LandKinds)
                    {
                        Report($"Towns, woods and roads, part {piece + 1} of {pieces.Count}", 0.05 + 0.15 * piece / pieces.Count);
                        if (!store.HasLand(info.Section.Id, kind, piece))
                            store.SaveLand(info.Section.Id, kind, piece, await (kind == "roads"
                                ? overpass.RoadsAsync(pieces[piece], cancel) : overpass.LandAsync(pieces[piece], cancel)));
                    }
                store.Save(info = info with { Content = OverpassClient.SectionContent });
            }

            NetworkData network;
            using (var map = new MapData([store.LoadMap(info.Section.Id)]))
                network = OsmImporter.Import(map.Elements, "", "", "");
            Report("Heights", 0.2);
            await new ElevationStore(downloader, addresses, store.Heights).PrepareAsync(network, RouteBuilder.Landscape,
                files => store.Save(info = info with { Heights = files }),
                (done, count) => Report($"Heights, file {Math.Min(done + 1, count)} of {count}", 0.2 + 0.8 * done / Math.Max(1, count)),
                cancel);
            store.Save(info with { Complete = true });
            before += share;
        }
        progress.Report(new("Ready", 1, downloader.Received));
    }
}
