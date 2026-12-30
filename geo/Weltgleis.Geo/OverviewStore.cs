using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Weltgleis.Geo;

/// <summary>
/// The overview of areas that do not come with the game. The answers of the map server are kept, because an overview
/// of neighbouring areas can only be made of both together.
/// </summary>
public sealed class OverviewStore(string folder)
{
    private string Finished => Path.Combine(folder, "overview.json.gz");

    /// <summary>What has been loaded so far, or null.</summary>
    public RailNetwork? Load()
    {
        if (!File.Exists(Finished)) return null;
        try
        {
            using var file = File.OpenRead(Finished);
            return RailNetwork.Read(file);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or JsonException)
        {
            return null;
        }
    }

    public async Task AddAsync(GeoBox area, ServiceAddresses addresses, IProgress<BuildProgress> progress, CancellationToken cancel,
        HttpMessageHandler? handler = null)
    {
        using var downloader = new Downloader(handler);
        progress.Report(new("Asking the map server for the railways. This can take a minute.", 0.1, 0));
        var answer = await new OverpassClient(downloader, addresses).OverviewAsync(area, cancel);
        progress.Report(new("Finding the sections", 0.8, downloader.Received));
        await Task.Run(() =>
        {
            Directory.CreateDirectory(folder);
            var name = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(area.ToString())))[..16].ToLowerInvariant();
            using (var writer = new StreamWriter(new GZipStream(File.Create(Path.Combine(folder, $"area-{name}.json.gz")), CompressionLevel.Fastest)))
                writer.Write(answer);
            var builder = new RailNetworkBuilder();
            foreach (var file in Directory.GetFiles(folder, "area-*.json.gz"))
            {
                using var zip = new GZipStream(File.OpenRead(file), CompressionMode.Decompress);
                using var document = JsonDocument.Parse(zip);
                builder.Add(document);
            }
            using (var target = File.Create(Finished + ".part")) builder.Build().Write(target);
            File.Move(Finished + ".part", Finished, overwrite: true);
        }, cancel);
        progress.Report(new("Ready", 1, downloader.Received));
    }
}
