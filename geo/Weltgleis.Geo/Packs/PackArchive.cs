using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Weltgleis.Core;
using System.Text.Json.Serialization;

namespace Weltgleis.Geo.Packs;

/// <summary>A pack as the game can download it.</summary>
/// <param name="Format">Of the pack. The game skips what is newer than itself.</param>
/// <param name="File">Name of the archive, beside the index.</param>
/// <param name="Hash">See <see cref="PackArchive.Hash"/>.</param>
public sealed record PackEntry(string Id, string Name, string Description, string[] Authors, string License, int Format, double[] Area,
    string File, long Size, string Hash)
{
    private const double Beside = 1000, Step = 500; // m

    [JsonIgnore]
    public bool IsKnownFormat => Format == PackInfo.CurrentFormat;

    [JsonIgnore]
    public GeoBox Box => new(Area[0], Area[1], Area[2], Area[3]);

    internal bool IsValid => PackChecker.IsId(Id) && File == PackArchive.NameOf(Id, Hash) && Area is { Length: 4 };

    /// <summary>Whether a railway line comes within a kilometre of its area.</summary>
    public bool Touches(IEnumerable<GeoPoint> line)
    {
        var near = GeoBox.Around([new(Box.South, Box.West), new(Box.North, Box.East)], Beside);
        GeoPoint? last = null;
        foreach (var point in line)
        {
            // The points of the overview can be kilometres apart.
            var steps = last is { } from ? Math.Max(1, (int)Math.Ceiling(from.DistanceTo(point) / Step)) : 1;
            for (var i = 1; i <= steps; i++)
            {
                var (start, share) = (last ?? point, (double)i / steps);
                if (near.Contains(new(start.Latitude + (point.Latitude - start.Latitude) * share, start.Longitude + (point.Longitude - start.Longitude) * share))) return true;
            }
            last = point;
        }
        return false;
    }
}

/// <summary>The list of all packs. The game loads it whole and looks for itself, so nobody learns which line is driven.</summary>
public sealed record PackIndex(int Format, PackEntry[] Packs)
{
    public const string FileName = "index.json";
    private const int CurrentFormat = 1;

    public static PackIndex Empty { get; } = new(CurrentFormat, []);

    public static PackIndex FromJson(string json)
    {
        var index = JsonSerializer.Deserialize(json, PackJson.Compact.Of<PackIndex>()) ?? throw new JsonException("Empty index.");
        if (index.Format != CurrentFormat) throw new JsonException($"Unsupported index format {index.Format}.");
        return index with { Packs = index.Packs.Where(p => p is { IsValid: true }).DistinctBy(p => p.Id).ToArray() };
    }

    public string ToJson() => JsonSerializer.Serialize(this, PackJson.Indented.Of<PackIndex>()) + "\n";

    /// <summary>Packs every folder below <paramref name="packs"/> and writes the index beside the archives.</summary>
    public static PackIndex Build(string packs, string output)
    {
        Directory.CreateDirectory(output);
        var entries = Directory.EnumerateDirectories(packs).Order(StringComparer.Ordinal).Select(folder =>
        {
            var info = PackInfo.FromJson(System.IO.File.ReadAllText(Path.Combine(folder, PackInfo.FileName)));
            var hash = PackArchive.Hash(folder);
            var file = PackArchive.NameOf(info.Id, hash);
            PackArchive.Create(folder, Path.Combine(output, file));
            return new PackEntry(info.Id, info.Name, info.Description, info.Authors, info.License, info.Format, info.Area, file,
                new FileInfo(Path.Combine(output, file)).Length, hash);
        }).ToArray();
        var index = new PackIndex(CurrentFormat, entries);
        System.IO.File.WriteAllText(Path.Combine(output, FileName), index.ToJson());
        return index;
    }
}

/// <summary>Packs a folder into one file and unpacks it again without trusting it.</summary>
public static class PackArchive
{
    private const int MostFiles = 1000;
    private static readonly EnumerationOptions NoLinks = new() { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };

    public static string NameOf(string id, string hash) => $"{id}-{(hash.Length >= 12 ? hash[..12] : hash)}.zip";

    /// <summary>The files that belong to a pack, by their path in it, in a fixed order. Links are left out.</summary>
    /// <param name="isPart">What belongs to it, if it is not a scenery pack. Has to refuse every path that leads out of the folder.</param>
    public static IReadOnlyList<string> FilesOf(string folder, Func<string, bool>? isPart = null) => Directory.EnumerateFiles(folder, "*", NoLinks)
        .Select(f => Path.GetRelativePath(folder, f).Replace('\\', '/'))
        .Where(isPart ?? IsPart).Order(StringComparer.Ordinal).ToList();

    private static bool IsPart(string path) => path is PackInfo.FileName or PackChanges.FileName || PackChecker.IsFile(path);

    /// <summary>A checksum over names and contents. It does not depend on how the files are compressed.</summary>
    public static string Hash(string folder, Func<string, bool>? isPart = null)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var file in FilesOf(folder, isPart))
        {
            hash.AppendData(Encoding.UTF8.GetBytes(file + "\n"));
            hash.AppendData(SHA256.HashData(File.ReadAllBytes(Path.Combine(folder, file))));
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    public static void Create(string folder, string file, Func<string, bool>? isPart = null)
    {
        using var zip = new ZipArchive(File.Create(file), ZipArchiveMode.Create);
        foreach (var name in FilesOf(folder, isPart))
        {
            var entry = zip.CreateEntry(name, CompressionLevel.SmallestSize);
            entry.LastWriteTime = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
            using var target = entry.Open();
            using var source = File.OpenRead(Path.Combine(folder, name));
            source.CopyTo(target);
        }
    }

    /// <summary>Unpacks into a new folder. Throws if it is not exactly what the index promised.</summary>
    public static void Extract(string file, string folder, string hash, Func<string, bool>? isPart = null, long largest = PackFiles.LargestPack)
    {
        using (var zip = ZipFile.OpenRead(file))
        {
            if (zip.Entries.Count > MostFiles) throw new InvalidDataException("The pack has too many files.");
            var left = largest;
            var buffer = new byte[81920];
            foreach (var entry in zip.Entries)
            {
                // Only known names, which cannot lead out of the folder.
                if (!(isPart ?? IsPart)(entry.FullName)) throw new InvalidDataException($"The pack contains {entry.FullName}, which does not belong there.");
                var target = Path.Combine(folder, entry.FullName);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                using var from = entry.Open();
                using var to = new FileStream(target, FileMode.CreateNew);
                for (int count; (count = from.Read(buffer)) > 0;)
                {
                    // The sizes in the archive itself could be wrong.
                    if ((left -= count) < 0) throw new InvalidDataException("The pack is too large.");
                    to.Write(buffer, 0, count);
                }
            }
        }
        if (Hash(folder, isPart) != hash) throw new InvalidDataException("The pack was changed on the way.");
    }
}
