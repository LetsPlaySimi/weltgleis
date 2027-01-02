using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Weltgleis.Core.Sound;

/// <summary>
/// What a sound can depend on, in SI units and pressures in bar. Everything is about one vehicle or one of its bogies. See docs/sound.md.
/// </summary>
public enum SoundInput
{
    /// <summary>Of the train, in m/s, whichever way it goes.</summary>
    Speed,
    /// <summary>Of the circumference of the wheels, which differs while they slip.</summary>
    WheelSpeed,
    /// <summary>How hard the motors pull, as a share of the most they can.</summary>
    Traction,
    /// <summary>The same for the electric brake.</summary>
    ElectricBrake,
    /// <summary>The greater one of these two.</summary>
    Effort,
    /// <summary>In the brake cylinders, in bar.</summary>
    CylinderPressure,
    /// <summary>How fast that pressure rises or falls, in bar per second.</summary>
    BrakeApplying,
    BrakeReleasing,
    /// <summary>How fast the driver's valve lets air out of the brake pipe, in bar per second.</summary>
    PipeVenting,
    /// <summary>Of the track, in 1/m.</summary>
    Curvature,
    /// <summary>1 on a bridge.</summary>
    Bridge,
    /// <summary>1 in a tunnel.</summary>
    Tunnel,
    /// <summary>1 by day, 0 by night.</summary>
    Daylight,
    /// <summary>1 while the train protection calls a sleepy driver.</summary>
    VigilanceTone,
    /// <summary>1 while its horn sounds.</summary>
    ProtectionHorn,
    /// <summary>1 while the horn is held and has air.</summary>
    HornLow,
    HornHigh,
    /// <summary>1 while the main switch of the train is on.</summary>
    MainSwitch,
    /// <summary>Of the vehicle, from 0, standing, to 1, at full speed.</summary>
    Compressor,
    /// <summary>1 while doors of the vehicle move.</summary>
    DoorsOpening,
    DoorsClosing,
    /// <summary>1 while the wiper goes to its other end, at the slow or at the fast pace, and 0 on its way back.</summary>
    WiperSlow,
    WiperFast,
}

/// <summary>
/// Where a sound comes from. The front is that of the train. That of the cab is only heard inside, and that of the surroundings from everywhere.
/// Warnings are heard in the cab, and quieter from outside: whoever drives must not miss them.
/// </summary>
public enum SoundPlace { Vehicle, Bogies, Cab, Surroundings, Front, Warnings }

/// <summary>What a wheel can hit: a joint between two rails, the tip of a switch blade, the gap where two rails cross.</summary>
public enum KnockKind { Joint, Blade, Frog, Crossing }

/// <summary>Who made a recording and what was done to it.</summary>
public sealed record SoundOrigin(string Author, string Source, string License, string Changes);

/// <summary>A value that follows an input along straight lines between points.</summary>
public sealed record SoundCurve
{
    public required SoundInput Input { get; init; }
    /// <summary>Pairs of the input and the value.</summary>
    public required double[][] Points { get; init; }
}

/// <summary>The pitch of a recording over its time.</summary>
/// <param name="Step">Seconds between two numbers.</param>
public sealed record SoundTrack(double Step, double[] Hertz);

/// <summary>A recording that goes on for as long as it is needed, see <see cref="RunPlayer"/>.</summary>
public sealed record SoundRun
{
    public required string File { get; init; }
    /// <summary>At which value of <see cref="SoundLayer.Along"/> it was recorded. Between two of them both are heard.</summary>
    public double For { get; init; }
    /// <summary>Only for recordings with a pitch that changes, such as motors.</summary>
    public SoundTrack? Track { get; init; }
    /// <summary>The parts that are good, from and to in seconds. All of it if left out.</summary>
    public double[][] Use { get; init; } = [];
    /// <summary>How far the pitch of a place may be away from the one that is wanted, as a share.</summary>
    public double Width { get; init; } = 0.16;
    /// <summary>Length of the pieces and of the change from one to the next, in seconds.</summary>
    public double Shortest { get; init; } = 0.7;
    public double Longest { get; init; } = 1.6;
    public double Fade { get; init; } = 0.22;
    /// <summary>It always begins with this many seconds from the beginning of the file, such as the first sound of a horn. 0 if it can begin anywhere.</summary>
    public double Start { get; init; }
}

/// <summary>When a sound starts: as soon as an input is above a value, and then not again before it was below another one.</summary>
/// <param name="Falls">The other way round: as soon as it is below, and not again before it was above.</param>
public sealed record SoundTrigger(SoundInput Input, double Above, double Below, bool Falls = false);

/// <summary>One sound. It has either <see cref="Runs"/>, or <see cref="Hits"/>, or <see cref="Once"/>.</summary>
public sealed record SoundLayer
{
    public required string Name { get; init; }
    public required SoundPlace At { get; init; }
    public SoundRun[] Runs { get; init; } = [];
    /// <summary>Files with one blow each. One of them is played for every wheelset that passes one of <see cref="On"/>.</summary>
    public string[] Hits { get; init; } = [];
    public KnockKind[] On { get; init; } = [];
    /// <summary>Length of a blow in seconds, if a file has many of them one after the other.</summary>
    public double? Each { get; init; }
    /// <summary>Files of which one is played when <see cref="When"/> says so, or after a pause as in <see cref="Every"/>.</summary>
    public string[] Once { get; init; } = [];
    public SoundTrigger? When { get; init; }
    /// <summary>The shortest and the longest time from one to the next, in seconds. For sounds that come by chance, such as birds.</summary>
    public double[]? Every { get; init; }
    /// <summary>What decides between several <see cref="Runs"/>.</summary>
    public SoundInput Along { get; init; }
    /// <summary>How much higher or lower each of <see cref="Hits"/> and <see cref="Once"/> may be by chance, as a share. An estimate.</summary>
    public double Vary { get; init; } = 0.05;
    /// <summary>In decibels. Several are added up. At -60 and below it is silent.</summary>
    public SoundCurve[] Volume { get; init; } = [];
    /// <summary>In hertz for recordings with a track, otherwise as a factor.</summary>
    public SoundCurve? Pitch { get; init; }
    /// <summary>Without a <see cref="Pitch"/>: how much a run may be read faster or slower to follow <see cref="Along"/>, as a share.</summary>
    public double Stretch { get; init; }
    /// <summary>The share of all bogies or vehicles that have this sound. It is thrown anew whenever it was silent.</summary>
    public double Share { get; init; } = 1;
    /// <summary>Only for vehicles of these kinds: locomotive, coach, wagon, and powered for all with a drive. For all if left out.</summary>
    public string[] Only { get; init; } = [];
}

/// <summary>The sounds of a vehicle, or those that all have in common: the file sounds.json. See docs/sound.md.</summary>
public sealed partial record SoundDefinition
{
    public const int CurrentFormat = 1;
    public const string FileName = "sounds.json", Folder = "sounds";
    private const int MostLayers = 40, MostFiles = 100;

    public required int Format { get; init; }
    /// <summary>Every recording by the name of its file.</summary>
    public required Dictionary<string, SoundOrigin> Files { get; init; }
    public required SoundLayer[] Layers { get; init; }

    private static readonly JsonSerializerOptions Loose = Options(false), Strict = Options(true);

    private static JsonSerializerOptions Options(bool strict) => new()
    {
        TypeInfoResolver = CoreJson.Default,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        UnmappedMemberHandling = strict ? JsonUnmappedMemberHandling.Disallow : JsonUnmappedMemberHandling.Skip,
        Converters = { CoreJson.Named<SoundInput>(), CoreJson.Named<SoundPlace>(), CoreJson.Named<KnockKind>() },
    };

    /// <param name="strict">Refuses what this version does not know. The game itself skips it.</param>
    public static SoundDefinition FromJson(string json, bool strict = false)
    {
        var sounds = JsonSerializer.Deserialize(json, (strict ? Strict : Loose).Of<SoundDefinition>()) ?? throw new JsonException("The file is empty.");
        return sounds.Format == CurrentFormat ? sounds : throw new JsonException($"Unsupported sound format {sounds.Format}. A newer version of the game may know it.");
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9_-]{0,59}\\.(wav|ogg)$")]
    private static partial Regex FilePattern();

    [GeneratedRegex("^CC(0-1\\.0|-BY(-SA)?(-(2\\.0|2\\.5|3\\.0|4\\.0))?)$")]
    private static partial Regex LicensePattern();

    /// <summary>Whether a file in the folder sounds can be called that.</summary>
    public static bool IsFile(string name) => FilePattern().IsMatch(name);

    /// <summary>What keeps it from being played.</summary>
    public IReadOnlyList<string> Problems()
    {
        var problems = new List<string>();
        void Need(bool good, string problem)
        {
            if (!good && problems.Count < 50) problems.Add(problem);
        }

        if (Files is null || Layers is null) return ["files and layers are missing."];
        Need(Files.Count <= MostFiles && Layers.Length <= MostLayers, $"At most {MostFiles} files and {MostLayers} layers are possible.");
        foreach (var (name, origin) in Files)
        {
            Need(IsFile(name), $"{name}: files are called like rolling-80.ogg, with the ending .wav or .ogg.");
            Need(origin is { Author.Length: > 0 and < 300, Source.Length: > 0 and < 500, Changes.Length: > 0 and < 500, License: not null } && LicensePattern().IsMatch(origin.License),
                $"{name}: say who recorded it (author), where it is from (source), what was changed (changes), and a licence like CC0-1.0, CC-BY-4.0 or CC-BY-SA-3.0.");
        }
        var used = new HashSet<string>();
        foreach (var layer in Layers)
        {
            if (layer is not { Name: not null, Runs: not null, Hits: not null, Once: not null, On: not null, Volume: not null, Only: not null })
            {
                Need(false, "A layer is empty.");
                continue;
            }
            void Here(bool good, string problem) => Need(good, $"{layer.Name}: {problem}");
            void File(string? name)
            {
                if (name is null || !Files.ContainsKey(name)) Here(false, $"{name} is not among the files.");
                else used.Add(name);
            }

            Here((layer.Runs.Length > 0 ? 1 : 0) + (layer.Hits.Length > 0 ? 1 : 0) + (layer.Once.Length > 0 ? 1 : 0) == 1, "a layer needs either runs, or hits, or once.");
            Here(layer.Hits.Length > 0 == layer.On.Length > 0, "hits need \"on\", which says what the wheels hit, and nothing else does.");
            Here((layer.When is null ? 0 : 1) + (layer.Every is null ? 0 : 1) == (layer.Once.Length > 0 ? 1 : 0), "once needs either \"when\" or \"every\", and nothing else does.");
            Here(layer.Every is null || layer.Every is [>= 1, var longest] && longest >= layer.Every[0], "\"every\" has the shortest and the longest time in seconds, at least 1.");
            Here(layer.When is null || layer.When.Above > layer.When.Below, "\"above\" has to be more than \"below\".");
            Here(layer.Hits.Length == 0 || layer.At is SoundPlace.Bogies or SoundPlace.Cab, "only bogies and the cab have hits.");
            Here(layer.Each is null or >= 0.05 and <= 30, "\"each\" is the length of one blow in seconds.");
            Here(layer.Share is > 0 and <= 1, "the share is more than 0 and at most 1.");
            Here(layer.Vary is >= 0 and <= 0.5, "\"vary\" is between 0 and 0.5.");
            Here(layer.Stretch is >= 0 and <= 0.5, "the stretch is between 0 and 0.5.");
            foreach (var curve in layer.Volume.Append(layer.Pitch).OfType<SoundCurve>()) Here(Curve.IsPossible(curve.Points), "the points of a curve are pairs of numbers, and the first of each grows.");
            Here(layer.Pitch is null || !Curve.IsPossible(layer.Pitch.Points) || layer.Pitch.Points.All(p => p[1] > 0), "a pitch is more than 0.");
            foreach (var file in layer.Hits.Concat(layer.Once)) File(file);
            for (var i = 0; i < layer.Runs.Length; i++)
            {
                var run = layer.Runs[i];
                File(run.File);
                Here(i == 0 || run.For > layer.Runs[i - 1].For, "\"for\" has to grow from run to run.");
                Here(run is { Shortest: >= 0.2, Longest: <= 30, Fade: >= 0.01 } && run.Longest >= run.Shortest && run.Fade < run.Shortest && run.Width is > 0 and <= 1, $"{run.File}: the pieces are not possible.");
                Here(run.Start is >= 0 and <= 30, $"{run.File}: the start is between 0 and 30 seconds.");
                Here(run.Use is not null && run.Use.All(u => u is [>= 0, var to] && to > u[0]), $"{run.File}: \"use\" has pairs of seconds, from and to.");
                Here(run.Track is null || run.Track is { Step: >= 0.01 and <= 1, Hertz.Length: > 1 and < 20000 } && run.Track.Hertz.All(h => h is > 1 and < 20000) && layer.Pitch is not null,
                    $"{run.File}: a track has a step in seconds and frequencies in hertz, and its layer needs a pitch.");
            }
        }
        foreach (var name in Files.Keys.Except(used)) Need(false, $"{name} is not used.");
        return problems;
    }
}
