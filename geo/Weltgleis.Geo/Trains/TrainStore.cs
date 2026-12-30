using System.Text.Json;
using Weltgleis.Core.Vehicles;
using Weltgleis.Geo.Packs;

namespace Weltgleis.Geo.Trains;

/// <summary>A vehicle that can be put into a train, with the liveries that are there for it.</summary>
public sealed record StockVehicle(VehicleInfo Info, VehicleDefinition Definition, IReadOnlyList<LiveryInfo> Liveries);

/// <summary>
/// The vehicles on this computer. Vehicles and liveries lie beside each other, each in a folder of its own with its
/// checksum in a file next to it, so that liveries can come and go one by one.
/// </summary>
public sealed class TrainStore(string folder)
{
    private const string PlanName = "train.json", MarkEnd = ".hash";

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
                return (JsonSerializer.Deserialize<PlannedVehicle[]>(File.ReadAllText(Path.Combine(folder, PlanName)), PackJson.Compact) ?? [])
                    .Where(p => p is { Vehicle: not null, Livery: not null }).ToArray();
            }
            catch (Exception e) when (e is JsonException or IOException)
            {
                return [];
            }
        }
        set => Write(Path.Combine(folder, PlanName), JsonSerializer.Serialize(value, PackJson.Indented));
    }

    /// <summary>The vehicles that have at least one livery.</summary>
    /// <param name="problems">Told about those that cannot be read.</param>
    public IReadOnlyList<StockVehicle> Vehicles(Action<string>? problems = null)
    {
        var keys = Keys();
        var vehicles = new List<StockVehicle>();
        foreach (var id in keys.Where(PackChecker.IsId))
        {
            try
            {
                var info = VehicleInfo.FromJson(File.ReadAllText(Path.Combine(FolderOf(id), VehicleInfo.FileName)));
                var definition = VehicleDefinition.FromJson(File.ReadAllText(Path.Combine(FolderOf(id), VehicleInfo.PhysicsName)));
                if (!VehicleShape.Of(definition).IsPossible) throw new JsonException("Impossible measures.");
                var liveries = keys.Where(k => k.StartsWith(id + ".", StringComparison.Ordinal))
                    .Select(k => LiveryInfo.FromJson(File.ReadAllText(Path.Combine(FolderOf(k), LiveryInfo.FileName))))
                    .Where(l => l.Paint is not null && TrainChecker.IsPaint(l.Paint)).OrderBy(l => l.Name, StringComparer.CurrentCulture).ToList();
                if (liveries.Count > 0) vehicles.Add(new(info, definition, liveries));
            }
            catch (Exception e) when (e is JsonException or IOException or InvalidOperationException or FormatException or UnauthorizedAccessException)
            {
                problems?.Invoke($"The vehicle {id} cannot be read: {e.Message}");
            }
        }
        return vehicles.OrderBy(v => v.Info.Kind).ThenBy(v => v.Info.Name, StringComparer.CurrentCulture).ToList();
    }

    public bool Has(string vehicle) => HashOf(vehicle) is not null;
    public bool Has(string vehicle, string livery) => Has(vehicle) && HashOf(TrainArchive.KeyOf(vehicle, livery)) is not null;

    /// <summary>Deletes a livery, and the vehicle with its last one.</summary>
    public void Remove(string vehicle, string livery)
    {
        if (!PackChecker.IsId(vehicle) || !PackChecker.IsId(livery)) return;
        Delete(TrainArchive.KeyOf(vehicle, livery));
        if (!Keys().Any(k => k.StartsWith(vehicle + ".", StringComparison.Ordinal))) Delete(vehicle);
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
            PackArchive.Extract(archive, fresh, hash, TrainArchive.IsPart);
            Delete(key);
            Directory.Move(fresh, FolderOf(key));
            Write(FolderOf(key) + MarkEnd, hash);
        }
        finally
        {
            if (Directory.Exists(fresh)) Directory.Delete(fresh, recursive: true);
        }
    }

    private IReadOnlyList<string> Keys() => !Directory.Exists(folder) ? [] : Directory.GetFiles(folder, "*" + MarkEnd)
        .Select(f => Path.GetFileName(f)[..^MarkEnd.Length]).Where(k => k.Split('.') is { Length: 1 or 2 } parts && parts.All(PackChecker.IsId) && Directory.Exists(FolderOf(k)))
        .Order(StringComparer.Ordinal).ToList();

    private string FolderOf(string key) => Path.Combine(folder, key);

    private void Delete(string key)
    {
        File.Delete(FolderOf(key) + MarkEnd);
        if (Directory.Exists(FolderOf(key))) Directory.Delete(FolderOf(key), recursive: true);
    }

    private static void Write(string file, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file + ".part", text);
        File.Move(file + ".part", file, overwrite: true);
    }
}
