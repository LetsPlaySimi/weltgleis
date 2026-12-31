using System.IO.Compression;
using System.Text.Json;
using Weltgleis.Core;
using System.Text.Json.Serialization;

namespace Weltgleis.Geo;

/// <summary>OpenStreetMap elements from one or more Overpass answers. What occurs in several of them counts once.</summary>
public sealed class MapData : IDisposable
{
    private readonly List<JsonDocument> _documents = [];

    public MapData(IEnumerable<string> answers)
    {
        foreach (var answer in answers) _documents.Add(JsonDocument.Parse(answer));
        Elements = _documents.SelectMany(d => d.RootElement.GetProperty("elements").EnumerateArray())
            .DistinctBy(e => (e.GetProperty("type").GetString(), e.GetProperty("id").GetInt64())).ToList();
    }

    public IReadOnlyList<JsonElement> Elements { get; }

    public void Dispose() => _documents.ForEach(d => d.Dispose());
}

/// <summary>A downloaded piece of the railway network.</summary>
public sealed record SectionInfo
{
    public required NetworkSection Section { get; init; }
    public required NetworkStation[] Stations { get; init; }
    /// <summary>See <see cref="RailNetwork.Reversals"/>, those at its stations.</summary>
    public long[][] Reversals { get; init; } = [];
    /// <summary>False as long as something is missing.</summary>
    public bool Complete { get; init; }
    /// <summary>What its map contains, see <see cref="OverpassClient.SectionContent"/>.</summary>
    public int Content { get; init; }
    /// <summary>Complete, but from before the game knew everything that it uses now. It still works.</summary>
    [JsonIgnore]
    public bool Outdated => Complete && Content < OverpassClient.SectionContent;
    /// <summary>The height tiles it needs, relative to the folder of the heights. Neighbours share some.</summary>
    public string[] Heights { get; init; } = [];

    public string Name => $"{Stations.First(s => s.Id == Section.Stations[0]).Name} – {Stations.First(s => s.Id == Section.Stations[^1]).Name}";
}

/// <summary>The sections on this computer: one folder each, and the height tiles they share.</summary>
public sealed class SectionStore(string folder, string heights)
{
    private const string InfoName = "section.json", MapName = "map.json.gz";
    private static readonly JsonSerializerOptions Options = new()
    {
        TypeInfoResolver = GeoJson.Default,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        IgnoreReadOnlyProperties = true,
    };

    /// <summary>Where the height tiles are.</summary>
    public string Heights => heights;

    /// <summary>All sections, also those that are not complete yet.</summary>
    public IReadOnlyList<SectionInfo> List() => !Directory.Exists(folder) ? [] : Directory.GetDirectories(folder)
        .Select(d => Read(Path.Combine(d, InfoName))).OfType<SectionInfo>()
        .OrderBy(i => i.Name, StringComparer.CurrentCulture).ToList();

    /// <summary>What can be driven on.</summary>
    public RailNetwork Network()
    {
        var complete = List().Where(i => i.Complete).ToList();
        return RailNetwork.Combine(complete.Select(i => new RailNetwork
        {
            Stations = i.Stations,
            Sections = [i.Section],
            Reversals = i.Reversals,
        }));
    }

    public void Save(SectionInfo info)
    {
        var file = Path.Combine(FolderOf(info.Section.Id), InfoName);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file + ".part", JsonSerializer.Serialize(info, Options.Of<SectionInfo>()));
        File.Move(file + ".part", file, overwrite: true);
    }

    public bool HasMap(string id) => File.Exists(Path.Combine(FolderOf(id), MapName));

    public void SaveMap(string id, string answer) => SaveAnswer(Path.Combine(FolderOf(id), MapName), answer);

    public string LoadMap(string id) => LoadAnswer(Path.Combine(FolderOf(id), MapName));

    /// <summary>What is beside the line, in pieces along it, see <see cref="OverpassClient.LandPieces"/>.</summary>
    /// <param name="kind">One of <see cref="LandKinds"/>.</param>
    public bool HasLand(string id, string kind, int piece) => File.Exists(LandFile(id, kind, piece));

    public void SaveLand(string id, string kind, int piece, string answer) => SaveAnswer(LandFile(id, kind, piece), answer);

    /// <summary>What is asked for separately: "land" is all that stands and grows, "roads" also has the platforms.</summary>
    public static readonly string[] LandKinds = ["land", "roads"];

    /// <summary>All pieces one after the other, because together they may be large. None for older sections.</summary>
    public IEnumerable<string> LoadLand(string id)
    {
        foreach (var kind in LandKinds)
            for (var piece = 0; HasLand(id, kind, piece); piece++) yield return LoadAnswer(LandFile(id, kind, piece));
    }

    private string LandFile(string id, string kind, int piece) => Path.Combine(FolderOf(id), $"{kind}-{piece}.json.gz");

    private static void SaveAnswer(string file, string answer)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using (var zip = new GZipStream(File.Create(file + ".part"), CompressionLevel.Optimal))
        using (var writer = new StreamWriter(zip)) writer.Write(answer);
        File.Move(file + ".part", file, overwrite: true);
    }

    private static string LoadAnswer(string file)
    {
        using var reader = new StreamReader(new GZipStream(File.OpenRead(file), CompressionMode.Decompress));
        return reader.ReadToEnd();
    }

    /// <summary>Deletes sections, and all height tiles that no other section needs.</summary>
    public void Delete(IReadOnlyCollection<string> ids)
    {
        foreach (var id in ids)
            if (Directory.Exists(FolderOf(id))) Directory.Delete(FolderOf(id), recursive: true);
        if (!Directory.Exists(heights)) return;
        var needed = List().SelectMany(i => i.Heights).ToHashSet();
        foreach (var file in Directory.GetFiles(heights, "*.tif*", SearchOption.AllDirectories))
        {
            var name = Path.GetRelativePath(heights, file).Replace('\\', '/');
            // Parts of an interrupted download belong to the file they will become.
            if (!needed.Contains(name[..(name.IndexOf(".tif", StringComparison.Ordinal) + 4)])) File.Delete(file);
        }
    }

    /// <summary>Bytes on the disk, including height tiles that others may use too.</summary>
    public long SizeOf(SectionInfo info) => RouteStore.SizeOf(FolderOf(info.Section.Id))
        + info.Heights.Select(h => new FileInfo(Path.Combine(heights, h))).Where(f => f.Exists).Sum(f => f.Length);

    private string FolderOf(string id) => id.StartsWith("s-", StringComparison.Ordinal) && id.Skip(2).All(char.IsAsciiLetterOrDigit)
        ? Path.Combine(folder, id) : throw new ArgumentException($"Not a section: {id}");

    private static SectionInfo? Read(string file)
    {
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllText(file), Options.Of<SectionInfo>());
        }
        catch (Exception e) when (e is JsonException or IOException or NotSupportedException)
        {
            return null;
        }
    }
}
