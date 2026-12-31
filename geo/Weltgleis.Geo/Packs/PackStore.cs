using System.Text.Json;
using Weltgleis.Core;
using Weltgleis.Core.Network;

namespace Weltgleis.Geo.Packs;

/// <summary>A pack on this computer.</summary>
/// <param name="Own">Whether the player is working on it, so it is not from the internet.</param>
public sealed record Pack(PackInfo Info, PackChanges Changes, string Folder, bool Own)
{
    public string FileOf(string path) => Path.Combine(Folder, path);
}

/// <summary>What the player wants to have of the packs.</summary>
public sealed record PackSettings
{
    /// <summary>Whether packs for a line are downloaded without asking.</summary>
    public bool Automatic { get; init; } = true;
    /// <summary>Ids that are not wanted.</summary>
    public string[] Off { get; init; } = [];
    /// <summary>The names to write into new packs.</summary>
    public string[] Authors { get; init; } = [];
}

/// <summary>
/// The packs on this computer: those from the internet in one folder and the player's own in another. An own one takes
/// the place of a downloaded one with the same id.
/// </summary>
public sealed class PackStore(string folder, string own)
{
    private const string SettingsName = "settings.json", MarkEnd = ".published";

    // ---- What there is

    public PackSettings Settings
    {
        get => Read<PackSettings>(Path.Combine(folder, SettingsName)) ?? new();
        set => Write(Path.Combine(folder, SettingsName), JsonSerializer.Serialize(value, PackJson.Indented.Of<PackSettings>()));
    }

    /// <summary>The index as it was last seen.</summary>
    public PackIndex Index
    {
        get
        {
            try
            {
                return PackIndex.FromJson(File.ReadAllText(Path.Combine(folder, PackIndex.FileName)));
            }
            catch (Exception e) when (e is JsonException or IOException)
            {
                return PackIndex.Empty;
            }
        }
        internal set => Write(Path.Combine(folder, PackIndex.FileName), value.ToJson());
    }

    /// <summary>The downloaded packs as they were in the index then.</summary>
    public IReadOnlyList<PackEntry> Installed() => !Directory.Exists(folder) ? [] : Directory.GetFiles(folder, "*.json")
        .Where(f => Path.GetFileName(f) is not (SettingsName or PackIndex.FileName)).Select(Read<PackEntry>).OfType<PackEntry>()
        .Where(e => e.IsValid && Directory.Exists(FolderOf(e.Id))).OrderBy(e => e.Name, StringComparer.CurrentCulture).ToList();

    /// <summary>The packs that the player is working on.</summary>
    public IReadOnlyList<Pack> Own() => !Directory.Exists(own) ? [] : Directory.GetDirectories(own)
        .Select(d => TryLoad(d, own: true, out _)).OfType<Pack>().OrderBy(p => p.Info.Name, StringComparer.CurrentCulture).ToList();

    /// <summary>All packs that change something along a route and are wanted, own ones last so that they win.</summary>
    /// <param name="problems">Told about packs that cannot be read.</param>
    public IReadOnlyList<Pack> For(NetworkData network, Action<string>? problems = null)
    {
        var line = LineOf(network);
        var mine = Own();
        var off = Settings.Off;
        var packs = new List<Pack>();
        foreach (var entry in Installed().Where(e => !off.Contains(e.Id) && mine.All(p => p.Info.Id != e.Id)).OrderBy(e => e.Id, StringComparer.Ordinal))
        {
            if (!Touches(entry, line)) continue;
            if (TryLoad(FolderOf(entry.Id), own: false, out var problem) is { } pack) packs.Add(pack);
            else problems?.Invoke(problem);
        }
        packs.AddRange(mine.Where(p => !off.Contains(p.Info.Id) && p.Changes.Area() is not null && Touches(EntryOf(p), line)));
        return packs;
    }

    /// <summary>The tracks of a route in short pieces, each a line of its own.</summary>
    public static IReadOnlyList<GeoPoint[]> LineOf(NetworkData network)
    {
        var nodes = network.Nodes.ToDictionary(n => n.Id, n => Projection.ToGeo(network.OriginLatitude, network.OriginLongitude, new Point(n.X, n.Z)));
        return network.Ways.Select(w => w.Nodes.Select(n => nodes[n]).ToArray()).ToList();
    }

    public static bool Touches(PackEntry entry, IEnumerable<IEnumerable<GeoPoint>> lines) => lines.Any(entry.Touches);

    private static PackEntry EntryOf(Pack pack) => new(pack.Info.Id, pack.Info.Name, "", [], "", PackInfo.CurrentFormat, pack.Info.Area, "", 0, "");

    // ---- Downloaded ones

    internal string ArchiveOf(PackEntry entry) => Path.Combine(folder, ".download", entry.File);

    /// <summary>Takes a downloaded archive in, in place of an older version.</summary>
    internal void Install(PackEntry entry, string archive)
    {
        var fresh = Path.Combine(folder, ".new-" + entry.Id);
        if (Directory.Exists(fresh)) Directory.Delete(fresh, recursive: true);
        try
        {
            PackArchive.Extract(archive, fresh, entry.Hash);
            Remove(entry.Id);
            Directory.Move(fresh, FolderOf(entry.Id));
            Write(Path.Combine(folder, entry.Id + ".json"), JsonSerializer.Serialize(entry, PackJson.Indented.Of<PackEntry>()));
        }
        finally
        {
            if (Directory.Exists(fresh)) Directory.Delete(fresh, recursive: true);
        }
    }

    /// <summary>Deletes a downloaded pack.</summary>
    public void Remove(string id)
    {
        if (!PackChecker.IsId(id)) return;
        File.Delete(Path.Combine(folder, id + ".json"));
        if (Directory.Exists(FolderOf(id))) Directory.Delete(FolderOf(id), recursive: true);
    }

    /// <summary>Says whether a pack is wanted.</summary>
    public void Switch(string id, bool on) => Settings = Settings with
    {
        Off = on ? Settings.Off.Where(o => o != id).ToArray() : [.. Settings.Off.Where(o => o != id), id],
    };

    // ---- Own ones

    /// <summary>Starts a new pack. The id is made from the name and gets a number if it is taken.</summary>
    public Pack Create(string name)
    {
        var (slug, taken) = (RouteStore.Slug(name) is { Length: > 0 } s ? s[..Math.Min(s.Length, 60)].Trim('-') : "scenery",
            Installed().Select(e => e.Id).Concat(Index.Packs.Select(p => p.Id)).ToHashSet());
        var id = slug;
        for (var i = 2; taken.Contains(id) || Directory.Exists(OwnFolder(id)); i++) id = $"{slug}-{i}";
        var pack = new Pack(new PackInfo
        {
            Format = PackInfo.CurrentFormat,
            Id = id,
            Name = name.Trim(),
            Authors = Settings.Authors,
            License = PackChecker.Licenses[0],
            Area = [0, 0, 0, 0],
        }, PackChanges.Empty, OwnFolder(id), Own: true);
        Save(pack);
        return pack;
    }

    /// <summary>A copy of a downloaded pack to work on. Published again, it updates the original.</summary>
    public Pack Copy(string id)
    {
        if (!PackChecker.IsId(id)) throw new ArgumentException($"Not a pack: {id}");
        if (!Directory.Exists(OwnFolder(id)))
        {
            foreach (var file in PackArchive.FilesOf(FolderOf(id)))
            {
                var target = Path.Combine(OwnFolder(id), file);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(Path.Combine(FolderOf(id), file), target);
            }
            MarkPublished(id);
        }
        return TryLoad(OwnFolder(id), own: true, out var problem) ?? throw new InvalidDataException(problem);
    }

    /// <summary>Writes an own pack with the area and the credits brought up to date, and returns it like that.</summary>
    public Pack Save(Pack pack)
    {
        if (!pack.Own) throw new InvalidOperationException("Downloaded packs are not changed.");
        var used = pack.Changes.Objects.Select(o => o.File).OfType<string>().ToHashSet();
        // Rounded outwards, about a metre.
        var area = pack.Changes.Area() is { } box
            ? new[] { Math.Floor(box.South * 1e5) / 1e5, Math.Floor(box.West * 1e5) / 1e5, Math.Ceiling(box.North * 1e5) / 1e5, Math.Ceiling(box.East * 1e5) / 1e5 }
            : pack.Info.Area;
        // A single thing has no area by itself.
        if (area[0] == area[2]) area[2] += 1e-5;
        if (area[1] == area[3]) area[3] += 1e-5;
        pack = pack with { Info = pack.Info with { Area = area } };
        Directory.CreateDirectory(pack.Folder);
        Write(pack.FileOf(PackChanges.FileName), pack.Changes.ToJson());
        Write(pack.FileOf(PackInfo.FileName), pack.Info.ToJson());
        return pack;
    }

    /// <summary>Copies a model or picture into an own pack.</summary>
    /// <returns>The pack with the credit for it, and the path of the file in it.</returns>
    public (Pack Pack, string File) AddFile(Pack pack, string source, FileCredit credit)
    {
        var ending = Path.GetExtension(source).ToLowerInvariant() is var e && e == ".jpeg" ? ".jpg" : e;
        var content = File.ReadAllBytes(source);
        var slug = RouteStore.Slug(Path.GetFileNameWithoutExtension(source)) is { Length: > 0 } s ? s[..Math.Min(s.Length, 60)].Trim('-') : "file";
        var (kind, path) = (ending == ".glb" ? "models" : "pictures", "");
        for (var i = 1; path == "" || File.Exists(pack.FileOf(path)); i++) path = $"{kind}/{slug}{(i == 1 ? "" : $"-{i}")}{ending}";
        if (PackFiles.Problems(Path.GetFileName(path), content).FirstOrDefault() is { } problem) throw new InvalidDataException(problem);
        Directory.CreateDirectory(Path.GetDirectoryName(pack.FileOf(path))!);
        File.WriteAllBytes(pack.FileOf(path), content);
        return (pack with { Info = pack.Info with { Files = new(pack.Info.Files) { [path] = credit } } }, path);
    }

    /// <summary>Deletes models and pictures that nothing uses any more. Not while they could still come back.</summary>
    public Pack Tidy(Pack pack)
    {
        var used = pack.Changes.Objects.Select(o => o.File).OfType<string>().ToHashSet();
        foreach (var file in PackArchive.FilesOf(pack.Folder))
            if (PackChecker.IsFile(file) && !used.Contains(file)) File.Delete(pack.FileOf(file));
        return Save(pack with { Info = pack.Info with { Files = new(pack.Info.Files.Where(f => used.Contains(f.Key)).ToDictionary()) } });
    }

    public void DeleteOwn(string id)
    {
        if (!PackChecker.IsId(id)) return;
        File.Delete(OwnFolder(id) + MarkEnd);
        if (Directory.Exists(OwnFolder(id))) Directory.Delete(OwnFolder(id), recursive: true);
    }

    /// <summary>Whether an own pack is the player's version of a published one, and not a new one with the same name.</summary>
    public bool IsPublished(string id) => File.Exists(OwnFolder(id) + MarkEnd);

    public void MarkPublished(string id)
    {
        Directory.CreateDirectory(own);
        File.WriteAllText(OwnFolder(id) + MarkEnd, "");
    }

    // ---- Files

    private string FolderOf(string id) => Path.Combine(folder, id);
    private string OwnFolder(string id) => Path.Combine(own, id);

    private static Pack? TryLoad(string path, bool own, out string problem)
    {
        problem = "";
        try
        {
            return new(PackInfo.FromJson(File.ReadAllText(Path.Combine(path, PackInfo.FileName))),
                PackChanges.FromJson(File.ReadAllText(Path.Combine(path, PackChanges.FileName))), path, own);
        }
        catch (Exception e) when (e is JsonException or IOException or InvalidOperationException or FormatException or UnauthorizedAccessException)
        {
            problem = $"The scenery {Path.GetFileName(path)} cannot be read: {e.Message}";
            return null;
        }
    }

    private static T? Read<T>(string file) where T : class
    {
        try
        {
            return File.Exists(file) ? JsonSerializer.Deserialize(File.ReadAllText(file), PackJson.Compact.Of<T>()) : null;
        }
        catch (Exception e) when (e is JsonException or IOException)
        {
            return null;
        }
    }

    private static void Write(string file, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file + ".part", text);
        File.Move(file + ".part", file, overwrite: true);
    }
}
