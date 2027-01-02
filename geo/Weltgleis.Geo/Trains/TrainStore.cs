using System.Text.Json;
using Weltgleis.Core;
using Weltgleis.Core.Simulation;
using Weltgleis.Core.Sound;
using Weltgleis.Core.Vehicles;
using Weltgleis.Geo.Packs;

namespace Weltgleis.Geo.Trains;

/// <summary>A livery with the folder of its files, or null if it has none.</summary>
public sealed record StockLivery(LiveryInfo Info, string? Folder);

/// <summary>A vehicle that can be put into a train, with the liveries that are there for it.</summary>
/// <param name="Folder">Where its files are, or null if it comes with the game and has none.</param>
/// <param name="Own">Whether somebody is working on it, so it is not from the internet.</param>
/// <param name="Sounds">The folder with its sounds.json, or null if it has no sounds of its own.</param>
public sealed record StockVehicle(VehicleInfo Info, VehicleDefinition Definition, IReadOnlyList<StockLivery> Liveries, string? Folder, bool Own = false, string? Sounds = null)
{
    /// <summary>The file with the model, or null if the vehicle has none.</summary>
    public string? Model => Folder is not null && Path.Combine(Folder, VehicleFiles.Model) is var file && File.Exists(file) ? file : null;
}

/// <summary>
/// The vehicles on this computer. Vehicles and liveries lie beside each other, each in a folder of its own with its
/// checksum in a file next to it, so that liveries can come and go one by one. Vehicles that the player is working on are
/// in another folder, laid out like the repository.
/// </summary>
public sealed class TrainStore(string folder, string own)
{
    private const string PlanName = "train.json", ServiceName = "service.json", MarkEnd = ".hash";

    /// <summary>The index as it was last seen.</summary>
    public TrainIndex Index
    {
        get
        {
            try
            {
                return TrainIndex.FromJson(File.ReadAllText(Path.Combine(folder, TrainIndex.FileName)));
            }
            catch (Exception e) when (e is JsonException or IOException)
            {
                return TrainIndex.Empty;
            }
        }
        internal set => Write(Path.Combine(folder, TrainIndex.FileName), value.ToJson());
    }

    /// <summary>The train that the player put together last. Its vehicles may be gone by now.</summary>
    public IReadOnlyList<PlannedVehicle> Plan
    {
        get
        {
            try
            {
                return (JsonSerializer.Deserialize(File.ReadAllText(Path.Combine(folder, PlanName)), PackJson.Compact.Of<PlannedVehicle[]>()) ?? [])
                    .Where(p => p is { Vehicle: not null, Livery: not null }).ToArray();
            }
            catch (Exception e) when (e is JsonException or IOException)
            {
                return [];
            }
        }
        set => Write(Path.Combine(folder, PlanName), JsonSerializer.Serialize([.. value], PackJson.Indented.Of<PlannedVehicle[]>()));
    }

    /// <summary>What the player wrote on the signs last.</summary>
    public TrainService Service
    {
        get
        {
            try
            {
                return (JsonSerializer.Deserialize(File.ReadAllText(Path.Combine(folder, ServiceName)), PackJson.Compact.Of<TrainService>()) ?? new()).Tidy();
            }
            catch (Exception e) when (e is JsonException or IOException)
            {
                return new();
            }
        }
        set => Write(Path.Combine(folder, ServiceName), JsonSerializer.Serialize(value.Tidy(), PackJson.Indented.Of<TrainService>()));
    }

    /// <summary>All vehicles that have at least one livery. Own ones come first and take the place of downloaded ones.</summary>
    /// <param name="problems">Told about those that cannot be read.</param>
    public IReadOnlyList<StockVehicle> Vehicles(Action<string>? problems = null)
    {
        var keys = Keys();
        var mine = !Directory.Exists(own) ? [] : Directory.GetDirectories(own).Where(d => PackChecker.IsId(Path.GetFileName(d))).ToList();
        var vehicles = mine.Select(d => TryLoad(d, Path.Combine(d, VehicleInfo.Liveries) is var l && Directory.Exists(l) ? Directory.GetDirectories(l) : [], true)).OfType<StockVehicle>().ToList();
        vehicles.AddRange(keys.Where(k => PackChecker.IsId(k) && vehicles.All(v => v.Info.Id != k))
            .Select(id => TryLoad(FolderOf(id), keys.Where(k => k.StartsWith(id + ".", StringComparison.Ordinal)).Select(FolderOf), false)).OfType<StockVehicle>().ToList());
        return vehicles.OrderByDescending(v => v.Own).ThenBy(v => v.Info.Kind).ThenBy(v => v.Info.Name, StringComparer.CurrentCulture).ToList();

        StockVehicle? TryLoad(string place, IEnumerable<string> liveries, bool isOwn)
        {
            try
            {
                var info = VehicleInfo.FromJson(File.ReadAllText(Path.Combine(place, VehicleInfo.FileName)));
                var definition = VehicleDefinition.FromJson(File.ReadAllText(Path.Combine(place, VehicleInfo.PhysicsName)));
                if (!VehicleShape.Of(definition).IsPossible) throw new JsonException("Impossible measures.");
                // Published vehicles do not say it yet, and older games refuse what they do not know.
                if (info.Kind == VehicleKind.Coach) definition = definition with { Doors = definition.Doors ?? Doors.Usual };
                var there = liveries.Select(l => new StockLivery(LiveryInfo.FromJson(File.ReadAllText(Path.Combine(l, LiveryInfo.FileName))), l))
                    .Where(l => l.Info.Paint is null || TrainChecker.IsPaint(l.Info.Paint)).OrderBy(l => l.Info.Name, StringComparer.CurrentCulture).ToList();
                var sounds = isOwn ? place : FolderOf(VehicleFiles.SoundsOf(info.Id));
                return there.Count > 0 ? new(info, definition, there, place, isOwn, File.Exists(Path.Combine(sounds, SoundDefinition.FileName)) ? sounds : null) : null;
            }
            catch (Exception e) when (e is JsonException or IOException or InvalidOperationException or FormatException or UnauthorizedAccessException)
            {
                problems?.Invoke($"The vehicle {Path.GetFileName(place)} cannot be read: {e.Message}");
                return null;
            }
        }
    }

    /// <summary>Whether nothing was downloaded yet.</summary>
    public bool IsEmpty => Liveries().Count == 0;

    public bool Has(string vehicle) => HashOf(vehicle) is not null;
    public bool Has(string vehicle, string livery) => Has(vehicle) && HashOf(VehicleFiles.KeyOf(vehicle, livery)) is not null;

    /// <summary>Deletes a livery, and the vehicle with its last one.</summary>
    public void Remove(string vehicle, string livery)
    {
        if (!PackChecker.IsId(vehicle) || !PackChecker.IsId(livery)) return;
        Delete(VehicleFiles.KeyOf(vehicle, livery));
        if (!Keys().Any(k => k.StartsWith(vehicle + ".", StringComparison.Ordinal)))
        {
            Delete(vehicle);
            RemoveSounds(vehicle);
        }
    }

    internal void RemoveSounds(string vehicle)
    {
        if (PackChecker.IsId(vehicle)) Delete(VehicleFiles.SoundsOf(vehicle));
    }

    /// <summary>The checksum of what is here under a name, or null if there is nothing.</summary>
    internal string? HashOf(string key)
    {
        var mark = FolderOf(key) + MarkEnd;
        return File.Exists(mark) && Directory.Exists(FolderOf(key)) ? File.ReadAllText(mark) : null;
    }

    /// <summary>The liveries on this computer, as pairs of a vehicle and a livery.</summary>
    internal IReadOnlyList<(string Vehicle, string Livery)> Liveries() => Keys().Select(k => k.Split('.')).Where(k => k.Length == 2).Select(k => (k[0], k[1])).ToList();

    internal string ArchiveOf(string file) => Path.Combine(folder, ".download", file);

    /// <summary>Takes a downloaded archive in, in place of an older version.</summary>
    internal void Install(string key, string hash, string archive)
    {
        var fresh = Path.Combine(folder, ".new", key);
        if (Directory.Exists(fresh)) Directory.Delete(fresh, recursive: true);
        try
        {
            PackArchive.Extract(archive, fresh, hash, key.StartsWith(VehicleFiles.SoundsOf(""), StringComparison.Ordinal) ? VehicleFiles.IsSoundPart : VehicleFiles.IsPart, VehicleFiles.LargestArchive);
            Delete(key);
            Directory.CreateDirectory(Path.GetDirectoryName(FolderOf(key))!);
            Directory.Move(fresh, FolderOf(key));
            Write(FolderOf(key) + MarkEnd, hash);
        }
        finally
        {
            if (Directory.Exists(fresh)) Directory.Delete(fresh, recursive: true);
        }
    }

    // ---- Pictures for the list of downloads

    /// <summary>The file with the picture of a livery that is not downloaded yet. It may not be there.</summary>
    public string? PictureOf(LiveryEntry livery) => livery.Picture is null ? null : Path.Combine(folder, ".pictures", livery.Picture);

    /// <summary>Deletes the pictures that the index does not name any more.</summary>
    internal void TidyPictures()
    {
        var place = Path.Combine(folder, ".pictures");
        if (!Directory.Exists(place)) return;
        var wanted = Index.Vehicles.SelectMany(v => v.Liveries).Select(l => l.Picture).ToHashSet();
        foreach (var file in Directory.GetFiles(place)) if (!wanted.Contains(Path.GetFileName(file))) File.Delete(file);
    }

    // ---- Files

    private IReadOnlyList<string> Keys() => !Directory.Exists(folder) ? [] : Directory.GetFiles(folder, "*" + MarkEnd)
        .Select(f => Path.GetFileName(f)[..^MarkEnd.Length]).Where(k => k.Split('.') is { Length: 1 or 2 } parts && parts.All(PackChecker.IsId) && Directory.Exists(FolderOf(k)))
        .Order(StringComparer.Ordinal).ToList();

    private string FolderOf(string key) => Path.Combine(folder, key);

    private void Delete(string key)
    {
        if (File.Exists(FolderOf(key) + MarkEnd)) File.Delete(FolderOf(key) + MarkEnd);
        if (Directory.Exists(FolderOf(key))) Directory.Delete(FolderOf(key), recursive: true);
    }

    private static void Write(string file, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file + ".part", text);
        File.Move(file + ".part", file, overwrite: true);
    }
}
