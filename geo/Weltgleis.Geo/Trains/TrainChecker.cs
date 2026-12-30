using System.Text.Json;
using System.Text.RegularExpressions;
using Weltgleis.Core.Vehicles;
using Weltgleis.Geo.Packs;

namespace Weltgleis.Geo.Trains;

/// <summary>Finds everything that keeps a vehicle from being published. The check on GitHub uses it.</summary>
public static partial class TrainChecker
{
    private const int LongestText = 60, LongestDescription = 1000, MostBands = 20;
    private const double Highest = 6; // m above the rails

    [GeneratedRegex("^#[0-9a-f]{6}$")]
    private static partial Regex ColourPattern();

    private static bool IsColour(string? colour) => colour is not null && ColourPattern().IsMatch(colour);
    private static bool IsPlain(string? text, int longest) => text is not null && text.Length <= longest && !text.Any(c => char.IsControl(c) && c != '\n');
    private static bool IsName(string? text) => IsPlain(text, LongestText) && text!.Trim().Length > 0;

    internal static bool IsPaint(Paint paint) => IsColour(paint.Body) && IsColour(paint.Roof) && IsColour(paint.Underframe) && IsColour(paint.TextColour)
        && IsPlain(paint.Text, LongestText) && paint.Bands is { Length: <= MostBands } bands
        && bands.All(b => b is not null && IsColour(b.Colour) && b.From >= 0 && b.To > b.From && b.To <= Highest);

    /// <param name="folder">With vehicle.json, physics.json and the folder liveries. Its name has to be the id.</param>
    public static IReadOnlyList<string> Check(string folder)
    {
        var problems = new List<string>();
        void Need(bool good, string problem)
        {
            if (!good && problems.Count < 50) problems.Add(problem);
        }

        CheckFiles(new DirectoryInfo(folder), problems);
        if (problems.Count > 0) return problems;
        var info = Load(folder, VehicleInfo.FileName, text => VehicleInfo.FromJson(text, strict: true), problems);
        var physics = Load(folder, VehicleInfo.PhysicsName, VehicleDefinition.FromJson, problems);
        if (info is null || physics is null) return problems;

        Need(new DirectoryInfo(folder).Name == info.Id, $"The folder has to be called {info.Id}, like the id.");
        Need(IsName(info.Name), $"The vehicle needs a name of at most {LongestText} characters.");
        Need(IsPlain(info.Description, LongestDescription), $"The description is longer than {LongestDescription} characters.");
        CheckOrigin("The vehicle", info.Authors, info.License);
        Need(VehicleShape.Of(physics).IsPossible, "physics.json: length and running gear do not fit together.");
        Need(info.Kind != VehicleKind.Locomotive || physics.Drive is not null, "A locomotive needs a drive in physics.json.");
        Need(physics.TopSpeed is not null, "physics.json does not say how fast the vehicle may run (maxSpeed).");

        var liveries = new DirectoryInfo(Path.Combine(folder, VehicleInfo.Liveries));
        var all = liveries.Exists ? liveries.GetDirectories().OrderBy(d => d.Name, StringComparer.Ordinal).ToArray() : [];
        Need(all.Length > 0, "The vehicle needs at least one livery.");
        foreach (var path in all)
        {
            var name = $"{VehicleInfo.Liveries}/{path.Name}";
            var there = new List<string>();
            if (Load(path.FullName, LiveryInfo.FileName, text => LiveryInfo.FromJson(text, strict: true), there) is not { } livery)
            {
                foreach (var problem in there) Need(false, $"{name}: {problem}");
                continue;
            }
            Need(path.Name == livery.Id, $"{name}: the folder has to be called {livery.Id}, like the id.");
            Need(IsName(livery.Name), $"{name} needs a name of at most {LongestText} characters.");
            CheckOrigin(name, livery.Authors, livery.License);
            Need(livery.Paint is not null && IsPaint(livery.Paint), $"{name}: the paint is impossible. Colours are like #1a2b3c, bands lie between 0 and {Highest} m.");
        }
        return problems;

        void CheckOrigin(string what, string[]? authors, string license)
        {
            Need(authors is { Length: > 0 and <= 50 } && authors.All(IsName), $"{what}: say who made it, at least one author.");
            Need(PackChecker.Licenses.Contains(license), $"{what}: the licence has to be one of {string.Join(", ", PackChecker.Licenses)}.");
        }
    }

    /// <summary>Only known names in known places, and no links, which could lead anywhere on the computer that packs them.</summary>
    private static void CheckFiles(DirectoryInfo folder, List<string> problems)
    {
        if (!PackChecker.IsId(folder.Name)) problems.Add($"{folder.Name}: ids may only have small letters, digits and single hyphens.");
        Look(folder, "", [VehicleInfo.FileName, VehicleInfo.PhysicsName, "README.md"], below => below == VehicleInfo.Liveries);
        var liveries = new DirectoryInfo(Path.Combine(folder.FullName, VehicleInfo.Liveries));
        if (problems.Count > 0 || !liveries.Exists) return;
        Look(liveries, VehicleInfo.Liveries + "/", [], PackChecker.IsId);
        if (problems.Count > 0) return;
        foreach (var livery in liveries.GetDirectories()) Look(livery, $"{VehicleInfo.Liveries}/{livery.Name}/", [LiveryInfo.FileName], _ => false);

        void Look(DirectoryInfo place, string path, string[] files, Func<string, bool> isFolder)
        {
            foreach (var entry in place.EnumerateFileSystemInfos())
            {
                if (entry.LinkTarget is not null) problems.Add($"{path}{entry.Name} is a link.");
                else if (entry is DirectoryInfo ? !isFolder(entry.Name) : !files.Contains(entry.Name)) problems.Add($"{path}{entry.Name} does not belong into a vehicle.");
            }
        }
    }

    private static T? Load<T>(string folder, string name, Func<string, T> read, List<string> problems) where T : class
    {
        try
        {
            return read(File.ReadAllText(Path.Combine(folder, name)));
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
