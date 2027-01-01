using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Weltgleis.Core.Looks;
using Weltgleis.Core.Cabin;
using Weltgleis.Core;
using Weltgleis.Core.Network;
using Weltgleis.Core.Terrain;
using Weltgleis.Core.Vehicles;
using Weltgleis.Geo.Trains;

namespace Weltgleis.Geo.Packs;

/// <summary>Where a model or picture comes from.</summary>
public sealed record FileCredit(string Author, string Source, string License);

/// <summary>Who made a pack and which area it changes: the file pack.json. See docs/pack-format.md.</summary>
public sealed record PackInfo
{
    public const int CurrentFormat = 1;
    public const string FileName = "pack.json";

    public required int Format { get; init; }
    /// <summary>The name of the folder.</summary>
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string Description { get; init; } = "";
    public required string[] Authors { get; init; }
    /// <summary>For everything in the pack that <see cref="Files"/> does not say otherwise. SPDX name.</summary>
    public required string License { get; init; }
    /// <summary>South, west, north, east in degrees. Computed from what is in the pack.</summary>
    public required double[] Area { get; init; }
    /// <summary>The credits for the models and pictures, by their path in the pack.</summary>
    public SortedDictionary<string, FileCredit> Files { get; init; } = [];

    public static PackInfo FromJson(string json, bool strict = false) => PackJson.Read<PackInfo>(json, strict) is var info && info.Format == CurrentFormat
        ? info : throw new JsonException($"Unsupported pack format {info.Format}. A newer version of the game may know it.");

    public string ToJson() => JsonSerializer.Serialize(this, PackJson.Indented.Of<PackInfo>()) + "\n";
}

/// <summary>A stroke of the brush. At is latitude and longitude, the rest is as in <see cref="GroundEdit"/>.</summary>
public sealed record PackGround(GroundTool Tool, double[] At, double Radius,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double Amount = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] LandCover Cover = LandCover.Unknown);

public sealed record PackClear(ClearKind What, double[] At, double Radius);

/// <summary>What the heights of an object refer to.</summary>
public enum HeightBase { Ground, Rails }

/// <summary>
/// Something that was placed. <see cref="ObjectCatalog"/> says which of the properties a kind has; one that is missing
/// has the usual value. Lengths are in metres, places are latitude and longitude.
/// </summary>
public sealed record PackObject
{
    public required string Kind { get; init; }
    /// <summary>Where it stands, for things at one place.</summary>
    public double[]? At { get; init; }
    /// <summary>The course of a line, or the corners of an area.</summary>
    public double[][]? Points { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public HeightBase On { get; init; }
    /// <summary>Metres above the ground or the rails.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double Up { get; init; }
    /// <summary>Degrees clockwise as seen from above. At 0 the width runs from west to east and the front is to the south.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double Turn { get; init; }
    public double? Width { get; init; }
    public double? Depth { get; init; }
    public double? Height { get; init; }
    public double? Roof { get; init; }
    public double? Scale { get; init; }
    public string? Colour { get; init; }
    public string? Text { get; init; }
    public RoadSurface? Surface { get; init; }
    /// <summary>The path of a model or picture in the pack.</summary>
    public string? File { get; init; }
    /// <summary>For signals: the OpenStreetMap keys after "railway:signal:", see docs/signals.md.</summary>
    public SortedDictionary<string, string>? Tags { get; init; }

    [JsonIgnore]
    public IEnumerable<double[]> Places => Points ?? (At is null ? [] : [At]);
}

/// <summary>Everything that a pack changes: the file changes.json.</summary>
public sealed record PackChanges
{
    public const string FileName = "changes.json";

    public required int Format { get; init; }
    /// <summary>Applied one after the other.</summary>
    public PackGround[] Ground { get; init; } = [];
    public PackClear[] Clear { get; init; } = [];
    public PackObject[] Objects { get; init; } = [];
    /// <summary>Corrections to signals on the map, as in the files in overrides/ in the user folder.</summary>
    public SortedDictionary<string, SignalOverride> Signals { get; init; } = [];

    public static PackChanges Empty { get; } = new() { Format = PackInfo.CurrentFormat };

    [JsonIgnore]
    public bool IsEmpty => Ground.Length + Clear.Length + Objects.Length + Signals.Count == 0;

    public static PackChanges FromJson(string json, bool strict = false)
    {
        var changes = PackJson.Read<PackChanges>(json, strict);
        if (changes.Format != PackInfo.CurrentFormat) throw new JsonException($"Unsupported pack format {changes.Format}. A newer version of the game may know it.");
        // Everything after this can rely on places being places.
        static bool Place(double[]? at) => at is { Length: 2 } && double.IsFinite(at[0]) && double.IsFinite(at[1]);
        if (changes.Ground is null || changes.Clear is null || changes.Objects is null || changes.Signals is null || changes.Signals.Values.Contains(null!)
            || !changes.Ground.All(g => Place(g?.At)) || !changes.Clear.All(c => Place(c?.At))
            || !changes.Objects.All(o => o is not null && (o.At is null || Place(o.At)) && (o.Points is null || o.Points.All(Place)) && o.Places.Any()))
            throw new JsonException("Something has an impossible place.");
        return changes;
    }

    /// <summary>One thing per line, so that changes can be compared and joined on GitHub.</summary>
    public string ToJson()
    {
        var text = new StringBuilder($"{{\n  \"format\": {Format}");
        void List<T>(string name, IReadOnlyCollection<T> items)
        {
            if (items.Count == 0) return;
            text.Append($",\n  \"{name}\": [\n    ").AppendJoin(",\n    ", items.Select(i => JsonSerializer.Serialize(i, PackJson.Compact.Of<T>()))).Append("\n  ]");
        }
        List("ground", Ground);
        List("clear", Clear);
        List("objects", Objects);
        if (Signals.Count > 0)
            text.Append(",\n  \"signals\": {\n    ").AppendJoin(",\n    ", Signals.Select(s =>
                $"{JsonSerializer.Serialize(s.Key, PackJson.Compact.Of<string>())}: {JsonSerializer.Serialize(s.Value, PackJson.Compact.Of<SignalOverride>())}")).Append("\n  }");
        return text.Append("\n}\n").ToString();
    }

    /// <summary>The box around everything that has a place, or null if there is nothing.</summary>
    public GeoBox? Area()
    {
        var places = Objects.SelectMany(o => o.Places).Select(p => new GeoPoint(p[0], p[1])).ToList();
        foreach (var (at, radius) in Ground.Select(g => (g.At, g.Radius)).Concat(Clear.Select(c => (c.At, c.Radius))))
        {
            var circle = GeoBox.Around([new(at[0], at[1])], radius);
            places.AddRange([new(circle.South, circle.West), new(circle.North, circle.East)]);
        }
        return places.Count == 0 ? null : GeoBox.Around(places, 0);
    }
}

internal static class PackJson
{
    public static JsonSerializerOptions Compact { get; } = Options(indented: false, strict: false);
    public static JsonSerializerOptions Indented { get; } = Options(indented: true, strict: false);
    private static readonly JsonSerializerOptions Strict = Options(indented: false, strict: true);

    /// <param name="strict">Refuses what this version does not know. The game itself skips it.</param>
    public static T Read<T>(string json, bool strict)
    {
        if (!strict && JsonNode.Parse(json, documentOptions: new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })
                is JsonObject root && root["format"]?.GetValue<int>() is { } format && format != PackInfo.CurrentFormat)
            throw new JsonException($"Unsupported pack format {format}. A newer version of the game may know it.");
        return JsonSerializer.Deserialize(json, (strict ? Strict : Compact).Of<T>()) ?? throw new JsonException("The file is empty.");
    }

    private static JsonSerializerOptions Options(bool indented, bool strict) => new()
    {
        TypeInfoResolver = GeoJson.Default,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = indented,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        UnmappedMemberHandling = strict ? JsonUnmappedMemberHandling.Disallow : JsonUnmappedMemberHandling.Skip,
        // Umlauts and the like stay readable; the files are never part of a web page.
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters =
        {
            CoreJson.Named<GroundTool>(), CoreJson.Named<LandCover>(), CoreJson.Named<ClearKind>(), CoreJson.Named<HeightBase>(), CoreJson.Named<RoadSurface>(),
            CoreJson.Named<VehicleKind>(), CoreJson.Named<BodyShell>(), CoreJson.Named<Cabs>(), CoreJson.Named<TextAlign>(),
        },
    };
}
