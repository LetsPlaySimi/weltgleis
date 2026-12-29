using System.Globalization;
using System.Text;
using System.Text.Json;
using Weltgleis.Core.Network;
using Weltgleis.Core.Terrain;

namespace Weltgleis.Geo;

/// <summary>Two places on the map that a route should connect.</summary>
public sealed record RouteRequest(GeoPoint From, GeoPoint To);

/// <summary>What a list of routes shows. Written last, so a route with this file is complete.</summary>
public sealed record RouteInfo(string Id, string Name, double Length, string Attribution, double? HeightSpacing,
    GeoPoint From, GeoPoint To);

/// <summary>The routes made on this computer, and the one that was interrupted.</summary>
public sealed class RouteStore(string folder)
{
    private const string InfoEnd = ".info.json", Unfinished = "unfinished.json";
    private static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public IReadOnlyList<RouteInfo> List() => !Directory.Exists(folder) ? [] : Directory.GetFiles(folder, "*" + InfoEnd)
        .Select(Read<RouteInfo>).OfType<RouteInfo>().Where(i => File.Exists(NetworkFile(i.Id)) && File.Exists(TerrainFile(i.Id)))
        .OrderBy(i => i.Name, StringComparer.CurrentCulture).ToList();

    public bool Contains(string id) => IsId(id) && File.Exists(InfoFile(id));

    public NetworkData LoadNetwork(string id) => NetworkData.FromJson(File.ReadAllText(NetworkFile(id)));

    public TerrainGrid LoadTerrain(string id)
    {
        using var stream = File.OpenRead(TerrainFile(id));
        return TerrainGrid.Read(stream);
    }

    public RouteInfo Save(NetworkData network, TerrainGrid terrain, double length)
    {
        GeoPoint At(string name)
        {
            var station = network.Stations.First(s => s.Name == name);
            return Projection.ToGeo(network.OriginLatitude, network.OriginLongitude, new Point(station.X, station.Z));
        }
        var info = new RouteInfo(IdOf(network), network.Name, length, network.Attribution, network.HeightSpacing,
            At(network.From), At(network.To));
        Directory.CreateDirectory(folder);
        File.Delete(InfoFile(info.Id));
        using (var stream = File.Create(TerrainFile(info.Id))) terrain.Write(stream);
        File.WriteAllText(NetworkFile(info.Id), network.ToJson());
        File.WriteAllText(InfoFile(info.Id), JsonSerializer.Serialize(info, Options));
        return info;
    }

    public void Delete(string id)
    {
        if (!IsId(id)) return;
        foreach (var file in new[] { InfoFile(id), NetworkFile(id), TerrainFile(id) }) File.Delete(file);
    }

    /// <summary>The route whose making was interrupted, to go on with it later.</summary>
    public RouteRequest? Interrupted
    {
        get => File.Exists(Path.Combine(folder, Unfinished)) ? Read<RouteRequest>(Path.Combine(folder, Unfinished)) : null;
        set
        {
            Directory.CreateDirectory(folder);
            if (value is null) File.Delete(Path.Combine(folder, Unfinished));
            else File.WriteAllText(Path.Combine(folder, Unfinished), JsonSerializer.Serialize(value, Options));
        }
    }

    /// <summary>Bytes in a folder and everything below it.</summary>
    public static long SizeOf(string path) => !Directory.Exists(path) ? 0
        : new DirectoryInfo(path).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);

    /// <summary>
    /// A file name from the names of the two stations. Corrections are stored under it, so it stays the same when a
    /// route is made again. Names without Latin letters fall back to the OpenStreetMap numbers.
    /// </summary>
    public static string IdOf(NetworkData network)
    {
        string Part(string name) => Slug(name) is { Length: > 0 } slug ? slug
            : network.Stations.First(s => s.Name == name).Id.ToString(CultureInfo.InvariantCulture);
        return $"my-{Part(network.From)}-{Part(network.To)}";
    }

    private static string Slug(string name)
    {
        var plain = name.ToLowerInvariant()
            .Replace("ä", "ae").Replace("ö", "oe").Replace("ü", "ue").Replace("ß", "ss").Normalize(NormalizationForm.FormD);
        var slug = new StringBuilder();
        foreach (var c in plain)
        {
            if (char.IsAsciiLetterOrDigit(c)) slug.Append(c);
            else if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && slug.Length > 0 && slug[^1] != '-')
                slug.Append('-');
        }
        return slug.ToString().Trim('-');
    }

    private static bool IsId(string id) => id.Length > 0 && id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');

    private static T? Read<T>(string file) where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(File.ReadAllText(file), Options);
        }
        catch (Exception e) when (e is JsonException or IOException)
        {
            return null;
        }
    }

    private string InfoFile(string id) => Path.Combine(folder, id + InfoEnd);
    private string NetworkFile(string id) => Path.Combine(folder, id + ".json");
    private string TerrainFile(string id) => Path.Combine(folder, id + ".terrain");
}
