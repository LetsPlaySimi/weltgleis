using System.Text.Json;
using System.Text.RegularExpressions;
using Weltgleis.Core.Cabin;
using Weltgleis.Core.Sound;
using Weltgleis.Core.Vehicles;
using Weltgleis.Geo.Packs;
using Weltgleis.Protection.Germany;

namespace Weltgleis.Geo.Trains;

/// <summary>Finds everything that keeps a vehicle from being published. The check on GitHub uses it.</summary>
public static partial class TrainChecker
{
    private const int LongestText = 60, LongestDescription = 1000, MostBands = 20;
    private const double Highest = 6, LengthTolerance = 0.5; // m
    private const string WearRule = "wear and age go from 0 (new) to 1 (neglected), and \"from\" is not above \"to\".";

    [GeneratedRegex("^#[0-9a-f]{6}$")]
    private static partial Regex ColourPattern();

    private static bool IsColour(string? colour) => colour is not null && ColourPattern().IsMatch(colour);
    private static bool IsPlain(string? text, int longest) => text is not null && text.Length <= longest && !text.Any(c => char.IsControl(c) && c != '\n');
    private static bool IsName(string? text) => IsPlain(text, LongestText) && text!.Trim().Length > 0;

    private static bool IsSource(string? text) => text is null || IsPlain(text, 500) && text.Trim().Length > 0;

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
        Need(IsSource(info.Source), "The source of the vehicle is empty or too long.");
        Need(info.Wear is null or { IsPossible: true }, $"{VehicleInfo.FileName}: {WearRule}");
        Need(info.Age is null or { IsPossible: true }, $"{VehicleInfo.FileName}: {WearRule}");
        var model = Read(VehicleFiles.Model) is { } content ? CheckModel(content, physics) : null;
        var hasModel = File.Exists(Path.Combine(folder, VehicleFiles.Model));
        var languages = CheckCab(model);
        CheckSigns(info.Signs, model);
        CheckSounds();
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
            Need(IsSource(livery.Source), $"{name}: the source is empty or too long.");
            Need(livery.Wear is null or { IsPossible: true }, $"{name}: {WearRule}");
            Need(livery.Language is null || languages.Contains(livery.Language), $"{name}: {CabDefinition.FileName} has no texts in the language {livery.Language}.");
            if (hasModel) CheckLook(path, name, livery, model);
            else Need(livery.Paint is not null && IsPaint(livery.Paint), $"{name}: without a {VehicleFiles.Model} the vehicle needs a paint. Colours are like #1a2b3c, bands lie between 0 and {Highest} m.");
            Need(SizeOf(path) <= VehicleFiles.LargestArchive, $"{name} is larger than {VehicleFiles.LargestArchive / 1_000_000} MB.");
        }
        return problems;

        // Gives back the languages that the screens know besides English.
        IReadOnlyCollection<string> CheckCab(ModelOutline? outline)
        {
            if (!File.Exists(Path.Combine(folder, CabDefinition.FileName))) return [];
            if (Load(folder, CabDefinition.FileName, text => CabDefinition.FromJson(text, strict: true), problems) is not { } cab) return [];
            var wrong = cab.Problems();
            foreach (var problem in wrong) Need(false, $"{CabDefinition.FileName}: {problem}");
            // Formulas and names of variables show when it is connected to a train.
            if (wrong.Count == 0)
                foreach (var problem in cab.Languages.Keys.Prepend(null).SelectMany(l => new Cab(cab.In(l), GermanProtection.Example()).Problems).Distinct()) Need(false, $"{CabDefinition.FileName}: {problem}");
            foreach (var picture in cab.Pictures())
            {
                if (!File.Exists(Path.Combine(folder, picture))) Need(false, $"{picture} is missing.");
                else Read(picture);
            }
            Need(physics.Cabs != Cabs.None, $"physics.json says that the vehicle has no cabs, but there is a {CabDefinition.FileName}.");
            if (!File.Exists(Path.Combine(folder, VehicleFiles.Model))) Need(false, $"A {CabDefinition.FileName} is of no use without a {VehicleFiles.Model}.");
            if (outline is null) return cab.Languages.Keys;
            foreach (var end in physics.Cabs == Cabs.Both ? new[] { VehicleFiles.FrontCab, VehicleFiles.RearCab } : [VehicleFiles.FrontCab])
            {
                if (outline.Below(end) is not { } parts) Need(false, $"{VehicleFiles.Model} has no {end} with the parts of the cab in it.");
                else foreach (var part in cab.Parts().Where(p => !parts.Any(n => CabDefinition.IsPart(n, p)))) Need(false, $"{VehicleFiles.Model}: there is no {part} in {end}.");
            }
            return cab.Languages.Keys;
        }

        void CheckSigns(VehicleSign[] signs, ModelOutline? outline)
        {
            var wrong = VehicleSign.Problems(signs);
            foreach (var problem in wrong) Need(false, $"{VehicleInfo.FileName}: {problem}");
            if (wrong.Count > 0) return;
            foreach (var sign in signs)
            {
                try
                {
                    _ = new Sign(sign, GermanProtection.Example());
                }
                catch (CabException e)
                {
                    Need(false, $"{VehicleInfo.FileName}: the sign {sign.Part}: {e.Message}");
                }
                Need(outline is null || outline.Nodes.Any(n => CabDefinition.IsPart(n.Name, sign.Part)), $"{VehicleFiles.Model}: there is no {sign.Part}.");
            }
            Need(signs.Length == 0 || File.Exists(Path.Combine(folder, VehicleFiles.Model)), $"Signs are of no use without a {VehicleFiles.Model}.");
        }

        void CheckSounds()
        {
            if (!File.Exists(Path.Combine(folder, SoundDefinition.FileName)))
            {
                Need(!Directory.Exists(Path.Combine(folder, SoundDefinition.Folder)), $"The folder {SoundDefinition.Folder} is of no use without a {SoundDefinition.FileName}.");
                return;
            }
            if (Load(folder, SoundDefinition.FileName, text => SoundDefinition.FromJson(text, strict: true), problems) is not { } sounds) return;
            var wrong = sounds.Problems();
            foreach (var problem in wrong) Need(false, $"{SoundDefinition.FileName}: {problem}");
            if (wrong.Count > 0) return;
            foreach (var name in sounds.Files.Keys) CheckSound(name);
            var all = new DirectoryInfo(Path.Combine(folder, SoundDefinition.Folder));
            if (!all.Exists) return;
            foreach (var file in all.EnumerateFiles().Where(f => !sounds.Files.ContainsKey(f.Name))) Need(false, $"{SoundDefinition.Folder}/{file.Name} is not in {SoundDefinition.FileName}.");
            Need(SizeOf(all) <= VehicleFiles.LargestSounds, $"All sounds together are larger than {VehicleFiles.LargestSounds / 1_000_000} MB.");
        }

        void CheckSound(string name)
        {
            var file = new FileInfo(Path.Combine(folder, SoundDefinition.Folder, name));
            if (!file.Exists || file.Length > VehicleFiles.LargestSounds)
            {
                Need(false, $"{SoundDefinition.Folder}/{name} is {(file.Exists ? $"larger than {VehicleFiles.LargestSounds / 1_000_000} MB" : "missing")}.");
                return;
            }
            var bytes = File.ReadAllBytes(file.FullName);
            try
            {
                if (file.Extension == ".wav") _ = SoundClip.FromWav(bytes);
                else Need(bytes.Length > 64 && bytes.AsSpan(0, 4).SequenceEqual("OggS"u8) && bytes.AsSpan(0, 64).IndexOf("vorbis"u8) > 0, $"{SoundDefinition.Folder}/{name} is not an OGG Vorbis file.");
            }
            catch (InvalidDataException e)
            {
                Need(false, $"{SoundDefinition.Folder}/{name}: {e.Message}");
            }
        }

        long SizeOf(DirectoryInfo place) => place.EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);

        // The content of a file that is fine by itself, or null.
        byte[]? Read(string path)
        {
            var file = new FileInfo(Path.Combine(folder, path));
            if (!file.Exists) return null;
            if (file.Length > VehicleFiles.LargestFile)
            {
                Need(false, $"{path} is larger than {VehicleFiles.LargestFile / 1_000_000} MB.");
                return null;
            }
            var bytes = File.ReadAllBytes(file.FullName);
            var wrong = PackFiles.Problems(path, bytes, VehicleFiles.LargestFile).ToList();
            foreach (var problem in wrong) Need(false, problem);
            return wrong.Count == 0 ? bytes : null;
        }

        ModelOutline? CheckModel(byte[] bytes, VehicleDefinition vehicle)
        {
            ModelOutline outline;
            try
            {
                outline = ModelOutline.Read(bytes);
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException or IndexOutOfRangeException or FormatException)
            {
                Need(false, $"{VehicleFiles.Model} is damaged.");
                return null;
            }
            var (low, high) = (outline.Low, outline.High);
            var (length, width) = (high.Z - low.Z, high.X - low.X);
            Need(Math.Abs(length - vehicle.Length) <= LengthTolerance, $"{VehicleFiles.Model} is {length:0.00} m long and {width:0.00} m wide, but physics.json says {vehicle.Length:0.00} m long. "
                + "Check the unit (metres), and that the vehicle lies along the Y axis in Blender.");
            Need(width is > 1.5f and < 4, $"{VehicleFiles.Model} is {width:0.00} m wide.");
            Need(Math.Abs(low.Z + high.Z) / 2 < 0.3 && Math.Abs(low.X + high.X) / 2 < 0.3, $"{VehicleFiles.Model}: the origin has to be in the middle of the vehicle.");
            Need(low.Y is > -0.1f and < 0.3f, $"{VehicleFiles.Model}: the lowest point is {low.Y:0.00} m high. The top of the rails has to be at 0.");
            var (front, rear) = (outline.Nodes.Count(n => n.Name == VehicleFiles.FrontBogie), outline.Nodes.Count(n => n.Name == VehicleFiles.RearBogie));
            Need(front == rear && front <= 1, $"{VehicleFiles.Model} needs one {VehicleFiles.FrontBogie} and one {VehicleFiles.RearBogie}, or none of them.");
            Need(front == 0 || outline.Nodes.Any(n => n.Name.StartsWith(VehicleFiles.Axle, StringComparison.Ordinal)), $"{VehicleFiles.Model}: the bogies have no wheelsets ({VehicleFiles.Axle}_1, ...).");
            return outline;
        }

        void CheckLook(DirectoryInfo path, string name, LiveryInfo livery, ModelOutline? outline)
        {
            Need(livery.Paint is null, $"{name}: the vehicle has a model, so the livery is made of textures. Remove the paint.");
            foreach (var side in new[] { VehicleFiles.Left, VehicleFiles.Right })
                Need(File.Exists(Path.Combine(path.FullName, side)), $"{name}: {side} is missing. The game makes it: see docs/train-format.md.");
            foreach (var file in path.EnumerateFiles("*", SearchOption.AllDirectories))
            {
                var inside = Path.GetRelativePath(path.FullName, file.FullName).Replace('\\', '/');
                if (inside == LiveryInfo.FileName) continue;
                Read($"{name}/{inside}");
                if (VehicleFiles.MaterialOf(inside) is { } material && outline is not null)
                    Need(outline.Materials.Contains(material), $"{name}/{inside}: the model has no material called {material}, only {string.Join(", ", outline.Materials)}.");
            }
        }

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
        Look(folder, "", [VehicleInfo.FileName, VehicleInfo.PhysicsName, VehicleFiles.Model, CabDefinition.FileName, SoundDefinition.FileName, "README.md"], below => below is VehicleInfo.Liveries or "cab" or SoundDefinition.Folder);
        var pictures = new DirectoryInfo(Path.Combine(folder.FullName, "cab"));
        if (problems.Count == 0 && pictures.Exists)
            foreach (var entry in pictures.EnumerateFileSystemInfos())
                if (entry.LinkTarget is not null || entry is DirectoryInfo || !CabDefinition.IsPicture($"cab/{entry.Name}")) problems.Add($"cab/{entry.Name} does not belong there. Pictures for screens are called like cab/arrow.png.");
        var sounds = new DirectoryInfo(Path.Combine(folder.FullName, SoundDefinition.Folder));
        if (problems.Count == 0 && sounds.Exists)
            foreach (var entry in sounds.EnumerateFileSystemInfos())
                if (entry.LinkTarget is not null || entry is DirectoryInfo || !SoundDefinition.IsFile(entry.Name)) problems.Add($"{SoundDefinition.Folder}/{entry.Name} does not belong there. Sounds are called like motor.wav or motor.ogg.");
        var liveries = new DirectoryInfo(Path.Combine(folder.FullName, VehicleInfo.Liveries));
        if (problems.Count > 0 || !liveries.Exists) return;
        Look(liveries, VehicleInfo.Liveries + "/", [], PackChecker.IsId);
        if (problems.Count > 0) return;
        foreach (var livery in liveries.GetDirectories())
        {
            Look(livery, $"{VehicleInfo.Liveries}/{livery.Name}/", [LiveryInfo.FileName, VehicleFiles.Left, VehicleFiles.Right], below => below == VehicleFiles.Textures);
            var textures = new DirectoryInfo(Path.Combine(livery.FullName, VehicleFiles.Textures));
            if (!textures.Exists) continue;
            foreach (var entry in textures.EnumerateFileSystemInfos())
                if (entry.LinkTarget is not null || entry is DirectoryInfo || VehicleFiles.MaterialOf($"{VehicleFiles.Textures}/{entry.Name}") is null)
                    problems.Add($"{VehicleInfo.Liveries}/{livery.Name}/{VehicleFiles.Textures}/{entry.Name} does not belong there. Textures are called like the material that they are for: paint.png.");
        }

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
