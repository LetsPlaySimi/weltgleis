using System.Text.Json;
using System.Text.Json.Serialization;
using Weltgleis.Core.Vehicles;
using Weltgleis.Geo.Packs;

namespace Weltgleis.Geo.Trains;

/// <summary>A livery as the game can download it.</summary>
public sealed record LiveryEntry(string Id, string Name, string[] Authors, string License, Paint Paint, string File, long Size, string Hash);

/// <summary>A vehicle as the game can download it. It is of use only together with one of its liveries.</summary>
/// <param name="Format">Of the vehicle. The game skips what is newer than itself.</param>
/// <param name="MaxSpeed">In m/s.</param>
/// <param name="Power">In watts, or null without a drive.</param>
public sealed record VehicleEntry(string Id, string Name, string Description, VehicleKind Kind, string[] Authors, string License, int Format,
    VehicleShape Shape, double? MaxSpeed, double? Power, string File, long Size, string Hash, LiveryEntry[] Liveries)
{
    [JsonIgnore]
    public bool IsKnownFormat => Format == VehicleInfo.CurrentFormat;

    internal bool IsValid => PackChecker.IsId(Id) && Name is not null && Authors is not null && File == PackArchive.NameOf(Id, Hash) && Shape is { IsPossible: true }
        && Liveries is not null && Liveries.All(l => l is { Name: not null, Authors: not null, Paint: not null } && PackChecker.IsId(l.Id)
            && l.File == PackArchive.NameOf(TrainArchive.KeyOf(Id, l.Id), l.Hash) && TrainChecker.IsPaint(l.Paint));
}

/// <summary>The list of all vehicles and liveries.</summary>
public sealed record TrainIndex(int Format, VehicleEntry[] Vehicles)
{
    public const string FileName = "index.json";
    private const int CurrentFormat = 1;

    public static TrainIndex Empty { get; } = new(CurrentFormat, []);

    public static TrainIndex FromJson(string json)
    {
        var index = JsonSerializer.Deserialize<Raw>(json, PackJson.Compact) ?? throw new JsonException("Empty index.");
        if (index.Format != CurrentFormat) throw new JsonException($"Unsupported index format {index.Format}.");
        // One by one, so that a vehicle of a newer kind does not hide the others.
        return new(index.Format, (index.Vehicles ?? []).Select(Entry).OfType<VehicleEntry>().Where(v => v.IsValid).DistinctBy(v => v.Id).ToArray());
    }

    public string ToJson() => JsonSerializer.Serialize(this, PackJson.Indented) + "\n";

    private static VehicleEntry? Entry(JsonElement element)
    {
        try
        {
            return element.Deserialize<VehicleEntry>(PackJson.Compact);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed record Raw(int Format, JsonElement[]? Vehicles);

    /// <summary>Packs every folder below <paramref name="vehicles"/> and writes the index beside the archives.</summary>
    public static TrainIndex Build(string vehicles, string output)
    {
        Directory.CreateDirectory(output);
        (string File, long Size, string Hash) Archive(string folder, string key)
        {
            var hash = PackArchive.Hash(folder, TrainArchive.IsPart);
            var file = PackArchive.NameOf(key, hash);
            PackArchive.Create(folder, Path.Combine(output, file), TrainArchive.IsPart);
            return (file, new FileInfo(Path.Combine(output, file)).Length, hash);
        }

        var entries = Directory.EnumerateDirectories(vehicles).Order(StringComparer.Ordinal).Select(folder =>
        {
            var info = VehicleInfo.FromJson(File.ReadAllText(Path.Combine(folder, VehicleInfo.FileName)));
            var physics = VehicleDefinition.FromJson(File.ReadAllText(Path.Combine(folder, VehicleInfo.PhysicsName)));
            var liveries = Directory.EnumerateDirectories(Path.Combine(folder, VehicleInfo.Liveries)).Order(StringComparer.Ordinal).Select(path =>
            {
                var livery = LiveryInfo.FromJson(File.ReadAllText(Path.Combine(path, LiveryInfo.FileName)));
                var (name, bytes, checksum) = Archive(path, TrainArchive.KeyOf(info.Id, livery.Id));
                return new LiveryEntry(livery.Id, livery.Name, livery.Authors, livery.License, livery.Paint, name, bytes, checksum);
            }).ToArray();
            var (file, size, hash) = Archive(folder, info.Id);
            return new VehicleEntry(info.Id, info.Name, info.Description, info.Kind, info.Authors, info.License, info.Format, VehicleShape.Of(physics),
                physics.TopSpeed, physics.Drive?.MaxPower, file, size, hash, liveries);
        }).ToArray();
        var index = new TrainIndex(CurrentFormat, entries);
        File.WriteAllText(Path.Combine(output, FileName), index.ToJson());
        return index;
    }
}

/// <summary>What the archives of vehicles and liveries are called and may contain.</summary>
public static class TrainArchive
{
    /// <summary>A name for a livery of a vehicle. Ids have no dots, so it cannot be mistaken for a vehicle.</summary>
    public static string KeyOf(string vehicle, string livery) => $"{vehicle}.{livery}";

    // Only files directly in the folder: the liveries of a vehicle have archives of their own.
    internal static bool IsPart(string path) => path is VehicleInfo.FileName or VehicleInfo.PhysicsName or LiveryInfo.FileName;
}
