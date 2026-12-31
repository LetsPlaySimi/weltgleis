using System.Text.Json;
using System.Text.Json.Serialization;

namespace Weltgleis.Core.Network;

/// <summary>A point of the track geometry. X is metres east, Z metres south of the origin.</summary>
public sealed record NodeData(long Id, double X, double Z,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Switch = false);

/// <summary>A piece of track with the same properties everywhere. Speeds in m/s, 0 = unknown.</summary>
public sealed record WayData
{
    public required long Id { get; init; }
    public required long[] Nodes { get; init; }
    /// <summary>Limit when running in the order of the nodes.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double SpeedForward { get; init; }
    public double SpeedBackward { get; init; }
    public bool Electrified { get; init; }
    public bool Bridge { get; init; }
    public bool Tunnel { get; init; }
    /// <summary>Yard, siding and spur tracks, which routes avoid.</summary>
    public bool Service { get; init; }
    /// <summary>The usual running direction relative to the node order: 1, -1 or 0 if the map does not say.</summary>
    public int Direction { get; init; }
    /// <summary>
    /// Height of the ground along the way in metres above sea level, evenly spaced from the first to the last
    /// node. Null where unknown.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double?[]? Ground { get; init; }
}

public sealed record StationData(long Id, string Name, double X, double Z);

/// <summary>
/// A retaining wall along the track. Each point is x, z, height of the foot, height of the top (metres above
/// sea level). Seen along the points, the track is on the left. A cut wall holds back higher ground beside the
/// track, any other wall holds up the track itself.
/// </summary>
public sealed record WallData
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Cut { get; init; }
    public required double[][] Points { get; init; }
}

/// <summary>
/// A signal or signal board. X and Z are where it belongs on the track, Dx and Dz the unit direction of travel
/// it is meant for. Tags are the OpenStreetMap keys after "railway:signal:"; a signal rule set gives them meaning.
/// </summary>
public sealed record SignalData
{
    public required long Id { get; init; }
    public required double X { get; init; }
    public required double Z { get; init; }
    public required double Dx { get; init; }
    public required double Dz { get; init; }
    /// <summary>The name on the signal, for example "N1".</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Ref { get; init; }
    public required Dictionary<string, string> Tags { get; init; }
}

/// <summary>A road, way or path that crosses one or more tracks on the level.</summary>
public sealed record CrossingData
{
    public required long Id { get; init; }
    /// <summary>The nodes at which it crosses a track.</summary>
    public required long[] Nodes { get; init; }
    /// <summary>The course of the road as x and z, some metres further than the tracks on both sides.</summary>
    public required double[][] Road { get; init; }
    /// <summary>In metres.</summary>
    public required double Width { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Unpaved { get; init; }
    /// <summary>"half" closes only the lane towards the tracks, "full" the whole road. Null without barriers.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Barrier { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Lights { get; init; }
    /// <summary>Whether crosses warn those on the road, as on public roads.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Crosses { get; init; }
}

/// <summary>A track network as stored in a route file. See docs/route-format.md.</summary>
public sealed record NetworkData
{
    public const int CurrentFormat = 1;

    public required int Format { get; init; }
    public required string Name { get; init; }
    public required string Attribution { get; init; }
    public required double OriginLatitude { get; init; }
    public required double OriginLongitude { get; init; }
    /// <summary>Height above sea level that is zero in the scene.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double OriginHeight { get; init; }
    /// <summary>Metres between the heights of the terrain model if it was a coarse one, otherwise null.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? HeightSpacing { get; init; }
    /// <summary>Whether trains keep to the left where there are two tracks. Counts where the map gives no direction.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool KeepLeft { get; init; }
    /// <summary>Names of the stations where a run starts and ends by default.</summary>
    public required string From { get; init; }
    public required string To { get; init; }
    /// <summary>Names of stations that the default run passes on the way, in order.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string[]? Via { get; init; }
    [JsonIgnore]
    public IReadOnlyList<string> Stops => [From, .. Via ?? [], To];
    public required NodeData[] Nodes { get; init; }
    public required WayData[] Ways { get; init; }
    public required StationData[] Stations { get; init; }
    /// <summary>Retaining walls found in the terrain model.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WallData[]? Walls { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SignalData[]? Signals { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CrossingData[]? Crossings { get; init; }

    private static readonly JsonSerializerOptions Options = new()
    {
        TypeInfoResolver = CoreJson.Default,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    public static NetworkData FromJson(string json)
    {
        var data = JsonSerializer.Deserialize(json, Options.Of<NetworkData>()) ?? throw new JsonException("Empty route file.");
        return data.Format == CurrentFormat ? data : throw new JsonException($"Unsupported route format {data.Format}.");
    }

    public string ToJson() => JsonSerializer.Serialize(this, Options.Of<NetworkData>());

    /// <summary>Applies a layer of corrections on top. Later layers win.</summary>
    public NetworkData Apply(NetworkOverrides overrides) => this with
    {
        KeepLeft = overrides.KeepLeft ?? KeepLeft,
        Ways = Ways.Select(w => overrides.Ways.TryGetValue($"osm:way/{w.Id}", out var o) ? o.ApplyTo(w) : w).ToArray(),
        Nodes = Nodes.Select(n => overrides.Nodes.TryGetValue($"osm:node/{n.Id}", out var o)
            ? n with { X = n.X + o.East, Z = n.Z - o.North }
            : n).ToArray(),
        Signals = Signals?
            .Where(s => !(overrides.Signals.TryGetValue($"osm:node/{s.Id}", out var o) && o.Remove))
            .Select(s => overrides.Signals.TryGetValue($"osm:node/{s.Id}", out var o) ? o.ApplyTo(s) : s)
            .ToArray(),
    };
}

public sealed record WayOverride
{
    public double? Speed { get; init; } // m/s, both directions
    public bool? Electrified { get; init; }
    public bool? Bridge { get; init; }
    public bool? Tunnel { get; init; }

    public WayData ApplyTo(WayData way) => way with
    {
        SpeedForward = Speed ?? way.SpeedForward,
        SpeedBackward = Speed ?? way.SpeedBackward,
        Electrified = Electrified ?? way.Electrified,
        Bridge = Bridge ?? way.Bridge,
        Tunnel = Tunnel ?? way.Tunnel,
    };
}

/// <summary>Moves a node, in metres.</summary>
public sealed record NodeOverride(double East = 0, double North = 0);

/// <summary>Corrects or removes a signal. A tag set to null is removed.</summary>
public sealed record SignalOverride
{
    public bool Remove { get; init; }
    public Dictionary<string, string?>? Tags { get; init; }

    public SignalData ApplyTo(SignalData signal)
    {
        var tags = new Dictionary<string, string>(signal.Tags);
        foreach (var (key, value) in Tags ?? [])
            if (value is null) tags.Remove(key);
            else tags[key] = value;
        return signal with { Tags = tags };
    }
}

/// <summary>Hand-made corrections, keyed by stable object ids such as "osm:way/123".</summary>
public sealed record NetworkOverrides
{
    public bool? KeepLeft { get; init; }
    public Dictionary<string, WayOverride> Ways { get; init; } = [];
    public Dictionary<string, NodeOverride> Nodes { get; init; } = [];
    public Dictionary<string, SignalOverride> Signals { get; init; } = [];

    private static readonly JsonSerializerOptions Options = new()
    {
        TypeInfoResolver = CoreJson.Default,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    public static NetworkOverrides FromJson(string json) =>
        JsonSerializer.Deserialize(json, Options.Of<NetworkOverrides>()) ?? new();
}
