using System.Text.Json;
using System.Text.Json.Serialization;

namespace Weltgleis.Core.Looks;

/// <summary>The levels that the player can choose from. Simple is the plain look without textures.</summary>
public enum GraphicsPreset { Simple, Low, Medium, High, Ultra }

/// <summary>How far away the detailed models are used.</summary>
public enum ModelDetail { Low, Medium, High, Ultra }

public enum TextureSize { Quarter, Half, Full }

public enum ShadowQuality { Off, Low, Medium, High }

/// <summary>
/// What the player wants to see, and what the computer can do. The first group switches single parts of the world between the
/// plain look and the detailed one, the second says how much effort goes into it. None of it changes how a train drives.
/// </summary>
public sealed record GraphicsSettings
{
    // ---- What looks real

    /// <summary>A photographed sky and light to match, instead of an even blue.</summary>
    public bool Light { get; init; }
    public bool Ground { get; init; }
    public bool Track { get; init; }
    public bool Catenary { get; init; }
    public bool Signals { get; init; }
    public bool Platforms { get; init; }
    public bool Trees { get; init; }
    /// <summary>Houses, roads, walls, bridges and tunnels.</summary>
    public bool Buildings { get; init; }
    /// <summary>Dirt and wear on the vehicles of the train.</summary>
    public bool Wear { get; init; } = true;

    // ---- How much effort

    public ModelDetail ModelDetail { get; init; } = ModelDetail.High;
    public TextureSize TextureSize { get; init; } = TextureSize.Full;
    /// <summary>Metres up to which trees, houses and stations are drawn. Signals are always seen from everywhere.</summary>
    public int ViewDistance { get; init; } = 2500;
    /// <summary>Percent of the trees and bushes that are there. It is always the same ones that are missing.</summary>
    public int TreeDensity { get; init; } = 100;
    public ShadowQuality Shadows { get; init; } = ShadowQuality.Medium;
    /// <summary>Soft shade in corners and under edges.</summary>
    public bool AmbientOcclusion { get; init; }
    /// <summary>Samples for each pixel: 0, 2, 4 or 8.</summary>
    public int AntiAliasing { get; init; }
    public bool VSync { get; init; } = true;

    /// <summary>Whether anything needs the textures.</summary>
    [JsonIgnore]
    public bool AnyDetail => Ground || Track || Catenary || Signals || Platforms || Trees || Buildings;

    private static readonly GraphicsSettings Detailed = new()
    {
        Light = true,
        Ground = true,
        Track = true,
        Catenary = true,
        Signals = true,
        Platforms = true,
        Trees = true,
        Buildings = true,
    };

    public static GraphicsSettings Of(GraphicsPreset preset) => preset switch
    {
        GraphicsPreset.Simple => new() { Wear = false },
        GraphicsPreset.Low => Detailed with
        {
            ModelDetail = ModelDetail.Low,
            TextureSize = TextureSize.Quarter,
            ViewDistance = 1000,
            TreeDensity = 50,
            Shadows = ShadowQuality.Low,
            AntiAliasing = 0,
        },
        GraphicsPreset.Medium => Detailed with
        {
            ModelDetail = ModelDetail.Medium,
            TextureSize = TextureSize.Half,
            ViewDistance = 1500,
            TreeDensity = 75,
            Shadows = ShadowQuality.Medium,
            AntiAliasing = 2,
        },
        GraphicsPreset.High => Detailed with { ModelDetail = ModelDetail.High, AmbientOcclusion = true, AntiAliasing = 4 },
        _ => Detailed with { ModelDetail = ModelDetail.Ultra, ViewDistance = 4000, Shadows = ShadowQuality.High, AmbientOcclusion = true, AntiAliasing = 8 },
    };

    /// <summary>The level that these settings are, or null if the player has changed something. VSync belongs to none.</summary>
    [JsonIgnore]
    public GraphicsPreset? Preset
    {
        get
        {
            foreach (var preset in Enum.GetValues<GraphicsPreset>())
                if (Of(preset) with { VSync = VSync } == this) return preset;
            return null;
        }
    }

    // ---- Storage

    private static readonly JsonSerializerOptions Options = new()
    {
        TypeInfoResolver = CoreJson.Default,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters = { CoreJson.Named<ModelDetail>(), CoreJson.Named<TextureSize>(), CoreJson.Named<ShadowQuality>() },
    };

    public string ToJson() => JsonSerializer.Serialize(this, Options.Of<GraphicsSettings>());

    /// <summary>Settings of an older or newer version keep what is known; numbers that make no sense are corrected.</summary>
    public static GraphicsSettings FromJson(string json)
    {
        var read = JsonSerializer.Deserialize(json, Options.Of<GraphicsSettings>()) ?? throw new JsonException("Empty graphics settings.");
        // Settings from before there was any wear: whoever had chosen the plain look keeps it.
        if (!json.Contains("\"wear\"", StringComparison.Ordinal)) read = read with { Wear = read.AnyDetail };
        return read with
        {
            ViewDistance = Math.Clamp(read.ViewDistance, 500, 6000),
            TreeDensity = Math.Clamp(read.TreeDensity, 0, 100),
            AntiAliasing = read.AntiAliasing switch { >= 8 => 8, >= 4 => 4, >= 2 => 2, _ => 0 },
        };
    }
}
