using System.Text.Json;
using System.Text.RegularExpressions;
using Weltgleis.Core.Terrain;

namespace Weltgleis.Geo.Packs;

/// <summary>Finds everything that keeps a pack from being published. The editor and the check on GitHub use the same one.</summary>
public static partial class PackChecker
{
    public static readonly IReadOnlyList<string> Licenses = ["CC-BY-SA-4.0", "CC-BY-4.0", "CC0-1.0"];
    private const int MostThings = 20_000, MostPoints = 500, LongestText = 60, LongestDescription = 1000;
    private const double WidestArea = 60_000, LargestBrush = 500; // m

    [GeneratedRegex("^[a-z0-9]+(-[a-z0-9]+)*$")]
    private static partial Regex IdPattern();

    [GeneratedRegex("^(models|pictures)/[a-z0-9][a-z0-9_-]*\\.(glb|png|jpg|webp)$")]
    private static partial Regex FilePattern();

    [GeneratedRegex("^#[0-9a-f]{6}$")]
    private static partial Regex ColourPattern();

    [GeneratedRegex("^osm:node/[0-9]+$")]
    private static partial Regex NodePattern();

    public static bool IsId(string id) => id.Length is > 0 and <= 80 && IdPattern().IsMatch(id);
    public static bool IsFile(string path) => path.Length <= 100 && FilePattern().IsMatch(path);

    /// <param name="folder">With pack.json and changes.json. Its name has to be the id.</param>
    public static IReadOnlyList<string> Check(string folder)
    {
        var problems = new List<string>();
        var info = Load(PackInfo.FileName, text => PackInfo.FromJson(text, strict: true));
        var changes = Load(PackChanges.FileName, text => PackChanges.FromJson(text, strict: true));
        if (info is null || changes is null) return problems;
        try
        {
            Check(folder, info, changes, problems);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NullReferenceException or IndexOutOfRangeException or ArgumentNullException)
        {
            // Lists can contain "null", which the reader lets pass.
            problems.Add($"Something is missing in the files ({e.Message})");
        }
        return problems;

        T? Load<T>(string name, Func<string, T> read) where T : class
        {
            try
            {
                var file = Path.Combine(folder, name);
                // A link could lead anywhere on the computer that checks the pack.
                if (new FileInfo(file).LinkTarget is null) return read(File.ReadAllText(file));
                problems.Add($"{name} is a link.");
            }
            catch (FileNotFoundException)
            {
                problems.Add($"{name} is missing.");
            }
            catch (Exception e) when (e is JsonException or IOException or InvalidOperationException or FormatException or UnauthorizedAccessException)
            {
                problems.Add($"{name}: {e.Message}");
            }
            return null;
        }
    }

    /// <summary>All files in a folder and below it, without following links.</summary>
    private static IEnumerable<string> Walk(DirectoryInfo folder, List<string> links)
    {
        foreach (var entry in folder.EnumerateFileSystemInfos())
        {
            if (entry.LinkTarget is not null) links.Add(entry.FullName);
            else if (entry is not DirectoryInfo below) yield return entry.FullName;
            else foreach (var file in Walk(below, links)) yield return file;
        }
    }

    private static void Check(string folder, PackInfo info, PackChanges changes, List<string> problems)
    {
        void Need(bool good, string problem)
        {
            if (!good && problems.Count < 50) problems.Add(problem);
        }
        bool Plain(string? text, int longest) => text is not null && text.Length <= longest && !text.Any(c => char.IsControl(c) && c != '\n');

        // ---- pack.json
        Need(IsId(info.Id), $"The id {info.Id} may only have small letters, digits and single hyphens.");
        Need(new DirectoryInfo(folder).Name == info.Id, $"The folder has to be called {info.Id}, like the id.");
        Need(Plain(info.Name, LongestText) && info.Name.Trim().Length > 0, $"The pack needs a name of at most {LongestText} characters.");
        Need(Plain(info.Description, LongestDescription), $"The description is longer than {LongestDescription} characters.");
        Need(info.Authors.Length is > 0 and <= 50 && info.Authors.All(a => Plain(a, LongestText) && a.Trim().Length > 0), "Say who made it: at least one author.");
        Need(Licenses.Contains(info.License), $"The licence has to be one of {string.Join(", ", Licenses)}.");

        // ---- changes.json
        Need(!changes.IsEmpty, "The pack does not change anything.");
        Need(changes.Objects.Length + changes.Ground.Length + changes.Clear.Length + changes.Signals.Count <= MostThings, $"More than {MostThings} things. Split the pack.");
        bool Place(double[]? p) => p is { Length: 2 } && p[0] is >= -85 and <= 85 && p[1] is >= -180 and <= 180;
        bool Brush(double[]? at, double radius) => Place(at) && radius is > 0 and <= LargestBrush;
        for (var i = 0; i < changes.Ground.Length; i++)
        {
            var g = changes.Ground[i];
            Need(Brush(g.At, g.Radius) && Math.Abs(g.Amount) <= (g.Tool == GroundTool.Raise ? 200 : 9000) && Enum.IsDefined(g.Cover), $"ground {i + 1} has an impossible place or size.");
        }
        for (var i = 0; i < changes.Clear.Length; i++) Need(Brush(changes.Clear[i].At, changes.Clear[i].Radius), $"clear {i + 1} has an impossible place or size.");
        foreach (var (id, signal) in changes.Signals)
        {
            Need(NodePattern().IsMatch(id), $"signals: {id} is not like osm:node/123.");
            Need(signal is not null && (signal.Tags ?? []).All(t => Plain(t.Key, LongestText) && (t.Value is null || Plain(t.Value, 200))), $"signals: {id} has impossible tags.");
        }

        var used = new HashSet<string>();
        for (var i = 0; i < changes.Objects.Length; i++)
        {
            var thing = changes.Objects[i];
            var name = $"Object {i + 1} ({thing.Kind})";
            if (ObjectCatalog.Find(thing.Kind) is not { } kind)
            {
                Need(false, $"{name}: there is no such kind.");
                continue;
            }
            var places = kind.Shape == ObjectShape.Point ? thing.Points is null && Place(thing.At)
                : thing.At is null && thing.Points is { Length: <= MostPoints } points && points.Length >= (kind.Shape == ObjectShape.Area ? 3 : 2) && points.All(Place);
            Need(places, $"{name} has an impossible place.");
            Need(double.IsFinite(thing.Turn) && Math.Abs(thing.Turn) <= 360, $"{name}: the turn is not between -360 and 360 degrees.");
            foreach (var field in Enum.GetValues<ObjectField>())
            {
                if (ObjectCatalog.Get(thing, field) is not { } value) continue;
                var limits = kind.Numbers.FirstOrDefault(n => n.Field == field);
                if (limits is null) Need(field == ObjectField.Up && value == 0, $"{name} has no {field.ToString().ToLowerInvariant()}.");
                else Need(value >= limits.Min && value <= limits.Max, $"{name}: {field.ToString().ToLowerInvariant()} has to be between {limits.Min} and {limits.Max}.");
            }
            Need(thing.Colour is null || kind.Colour is not null && ColourPattern().IsMatch(thing.Colour), $"{name}: the colour has to be like #1a2b3c.");
            Need(thing.Text is null || (kind.Text is not null || kind.Id == ObjectCatalog.Signal) && Plain(thing.Text, LongestText), $"{name}: the text is impossible.");
            Need(thing.Surface is null || kind.HasSurface, $"{name} has no surface.");
            Need(thing.Tags is null == (kind.Id != ObjectCatalog.Signal)
                && (thing.Tags ?? []).All(t => Plain(t.Key, LongestText) && Plain(t.Value, 200)), $"{name}: the tags are impossible.");
            Need(kind.File is null == thing.File is null, $"{name} {(kind.File is null ? "cannot have" : "needs")} a file.");
            if (kind.File is null || thing.File is null) continue;
            Need(IsFile(thing.File) && kind.File.Contains(Path.GetExtension(thing.File)), $"{name}: {thing.File} is not a file for this.");
            used.Add(thing.File);
        }

        if (problems.Count > 0) return;
        if (changes.Area() is { } area)
        {
            Need(info.Area is [var south, var west, var north, var east] && south <= area.South + 1e-5 && west <= area.West + 1e-5
                && north >= area.North - 1e-5 && east >= area.East - 1e-5, "The area in pack.json does not contain everything. Save the pack in the editor again.");
        }
        Need(info.Area is [var s, var w, var n, var e] && s < n && w < e && n - s < 1 && new GeoPoint(s, w).DistanceTo(new(n, e)) <= WidestArea,
            $"The area is impossible or larger than {WidestArea / 1000:0} km. Split the pack.");

        // ---- Files
        var root = Path.GetFullPath(folder);
        var links = new List<string>();
        var there = Walk(new DirectoryInfo(root), links).Select(f => Path.GetRelativePath(root, f).Replace('\\', '/')).ToHashSet();
        // A link could lead anywhere on the computer that packs it.
        foreach (var link in links) Need(false, $"{Path.GetRelativePath(root, link)} is a link.");
        foreach (var file in there.Where(f => f is not (PackInfo.FileName or PackChanges.FileName or "README.md")).Order())
        {
            if (!IsFile(file)) Need(false, $"{file} does not belong into a pack. Files are called like models/small-hut.glb or pictures/poster.png.");
            else if (!used.Contains(file)) Need(false, $"{file} is not used by any object.");
        }
        if (problems.Count > 0) return;
        foreach (var file in used.Order())
        {
            if (!there.Contains(file))
            {
                Need(false, $"{file} is missing.");
                continue;
            }
            Need(info.Files.TryGetValue(file, out var credit) && credit is not null && Licenses.Contains(credit.License) && Plain(credit.Author, 200)
                && credit.Author.Trim().Length > 0 && Plain(credit.Source, 500) && credit.Source.Trim().Length > 0,
                $"Say who made {file}, where it comes from and under which licence ({string.Join(", ", Licenses)}).");
            if (new FileInfo(Path.Combine(root, file)).Length > PackFiles.LargestFile) Need(false, $"{file} is larger than {PackFiles.LargestFile / 1_000_000} MB.");
            else foreach (var problem in PackFiles.Problems(file, File.ReadAllBytes(Path.Combine(root, file)))) Need(false, problem);
        }
        foreach (var file in info.Files.Keys.Where(f => !used.Contains(f))) Need(false, $"pack.json credits {file}, which is not used.");
        Need(there.Sum(f => new FileInfo(Path.Combine(root, f)).Length) <= PackFiles.LargestPack, $"The pack is larger than {PackFiles.LargestPack / 1_000_000} MB.");
    }
}
