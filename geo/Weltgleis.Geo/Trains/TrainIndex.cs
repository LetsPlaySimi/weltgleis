using System.Security.Cryptography;
using System.Text.Json;
using Weltgleis.Core;
using System.Text.Json.Serialization;
using Weltgleis.Core.Sound;
using Weltgleis.Core.Vehicles;
using Weltgleis.Geo.Packs;

namespace Weltgleis.Geo.Trains;

/// <summary>A livery as the game can download it.</summary>
/// <param name="Picture">Name of a picture from the side, beside the index, for vehicles with a model.</param>
public sealed record LiveryEntry(string Id, string Name, string[] Authors, string License, Paint? Paint, string? Picture, string File, long Size, string Hash);

/// <summary>The sounds of a vehicle, for games that know them.</summary>
public sealed record SoundsEntry(string File, long Size, string Hash);

/// <summary>A vehicle as the game can download it. It is of use only together with one of its liveries.</summary>
/// <param name="Format">Of the vehicle. The game skips what is newer than itself.</param>
/// <param name="MaxSpeed">In m/s.</param>
/// <param name="Power">In watts, or null without a drive.</param>
/// <param name="Sounds">Null if it has none of its own.</param>
public sealed record VehicleEntry(string Id, string Name, string Description, VehicleKind Kind, string[] Authors, string License, int Format,
    VehicleShape Shape, double? MaxSpeed, double? Power, string File, long Size, string Hash, LiveryEntry[] Liveries, SoundsEntry? Sounds = null)
{
    [JsonIgnore]
    public bool IsKnownFormat => Format == VehicleInfo.CurrentFormat;

    internal bool IsValid => PackChecker.IsId(Id) && Name is not null && Authors is not null && File == PackArchive.NameOf(Id, Hash) && Shape is { IsPossible: true }
        && (Sounds is null || Sounds.File == PackArchive.NameOf(Id + "_sounds", Sounds.Hash))
        && Liveries is not null && Liveries.All(l => l is { Name: not null, Authors: not null } && PackChecker.IsId(l.Id)
            && l.File == PackArchive.NameOf(VehicleFiles.KeyOf(Id, l.Id), l.Hash) && (l.Paint is null || TrainChecker.IsPaint(l.Paint))
            && (l.Picture is null ? l.Paint is not null : l.Picture.StartsWith(VehicleFiles.KeyOf(Id, l.Id) + "-", StringComparison.Ordinal) && IsPicture(l.Picture)));

    // The name goes into a path, and carries the checksum.
    private static bool IsPicture(string name) => name.Length < 200 && name.EndsWith(".png", StringComparison.Ordinal) && name[..^4].All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '-' or '.')
        && name.Length > 16 && name[^17] == '-';
}

/// <summary>The list of all vehicles and liveries.</summary>
public sealed record TrainIndex(int Format, VehicleEntry[] Vehicles)
{
    public const string FileName = "index.json";
    private const int CurrentFormat = 1;

    public static TrainIndex Empty { get; } = new(CurrentFormat, []);

    public static TrainIndex FromJson(string json)
    {
        var index = JsonSerializer.Deserialize(json, PackJson.Compact.Of<Raw>()) ?? throw new JsonException("Empty index.");
        if (index.Format != CurrentFormat) throw new JsonException($"Unsupported index format {index.Format}.");
        // One by one, so that a vehicle of a newer kind does not hide the others.
        return new(index.Format, (index.Vehicles ?? []).Select(Entry).OfType<VehicleEntry>().Where(v => v.IsValid).DistinctBy(v => v.Id).ToArray());
    }

    public string ToJson() => JsonSerializer.Serialize(this, PackJson.Indented.Of<TrainIndex>()) + "\n";

    private static VehicleEntry? Entry(JsonElement element)
    {
        try
        {
            return element.Deserialize(PackJson.Compact.Of<VehicleEntry>());
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal static string PictureHash(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content))[..12];

    internal sealed record Raw(int Format, JsonElement[]? Vehicles);

    /// <summary>Packs every folder below <paramref name="vehicles"/> and writes the index beside the archives.</summary>
    public static TrainIndex Build(string vehicles, string output)
    {
        Directory.CreateDirectory(output);
        (string File, long Size, string Hash) Archive(string folder, string key, Func<string, bool> isPart)
        {
            var hash = PackArchive.Hash(folder, isPart);
            var file = PackArchive.NameOf(key, hash);
            PackArchive.Create(folder, Path.Combine(output, file), isPart);
            return (file, new FileInfo(Path.Combine(output, file)).Length, hash);
        }

        var entries = Directory.EnumerateDirectories(vehicles).Order(StringComparer.Ordinal).Select(folder =>
        {
            var info = VehicleInfo.FromJson(File.ReadAllText(Path.Combine(folder, VehicleInfo.FileName)));
            var physics = VehicleDefinition.FromJson(File.ReadAllText(Path.Combine(folder, VehicleInfo.PhysicsName)));
            var liveries = Directory.EnumerateDirectories(Path.Combine(folder, VehicleInfo.Liveries)).Order(StringComparer.Ordinal).Select(path =>
            {
                var livery = LiveryInfo.FromJson(File.ReadAllText(Path.Combine(path, LiveryInfo.FileName)));
                var (name, bytes, checksum) = Archive(path, VehicleFiles.KeyOf(info.Id, livery.Id), VehicleFiles.IsPart);
                string? picture = null;
                if (File.Exists(Path.Combine(path, VehicleFiles.Left)))
                {
                    var content = File.ReadAllBytes(Path.Combine(path, VehicleFiles.Left));
                    picture = $"{VehicleFiles.KeyOf(info.Id, livery.Id)}-{PictureHash(content)}.png";
                    File.WriteAllBytes(Path.Combine(output, picture), content);
                }
                return new LiveryEntry(livery.Id, livery.Name, livery.Authors, livery.License, livery.Paint, picture, name, bytes, checksum);
            }).ToArray();
            var (file, size, hash) = Archive(folder, info.Id, VehicleFiles.IsPart);
            SoundsEntry? sounds = null;
            if (File.Exists(Path.Combine(folder, SoundDefinition.FileName)))
            {
                var (sound, bytes, checksum) = Archive(folder, info.Id + "_sounds", VehicleFiles.IsSoundPart);
                sounds = new(sound, bytes, checksum);
            }
            return new VehicleEntry(info.Id, info.Name, info.Description, info.Kind, info.Authors, info.License, info.Format, VehicleShape.Of(physics),
                physics.TopSpeed, physics.Drive?.MaxPower, file, size, hash, liveries, sounds);
        }).ToArray();
        var index = new TrainIndex(CurrentFormat, entries);
        File.WriteAllText(Path.Combine(output, FileName), index.ToJson());
        return index;
    }
}
