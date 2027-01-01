using System.Text.Json;
using System.Text.Json.Serialization;

namespace Weltgleis.Core.Looks;

/// <summary>The levels that the player can choose from. Simple is the plain look without textures, Cinematic is Ultra with all newer effects but motion blur.</summary>
public enum GraphicsPreset { Simple, Low, Medium, High, Ultra, Cinematic }

/// <summary>How far away the detailed models are used.</summary>
public enum ModelDetail { Low, Medium, High, Ultra }

public enum TextureSize { Quarter, Half, Full }

public enum ShadowQuality { Off, Low, Medium, High }

/// <summary>Better shade in corners than <see cref="GraphicsSettings.AmbientOcclusion"/>. With Bounce, surfaces also light up what is close to them.</summary>
public enum FineShade { Off, Fine, Bounce }

/// <summary>The pictures of the sky, each with a sun to match. Standard is the smaller picture that was there first, Sharp the same sky with four times the pixels.</summary>
public enum SkyPicture { Standard, Sharp, Clear, Evening, Overcast }

/// <summary>What mirrors its surroundings: water, or also rails, glass and paint. Everything mirrors the sky anyway.</summary>
public enum Reflections { Off, Water, Everything }

/// <summary>How much of an effect there is, and how much effort goes into it.</summary>
public enum EffectQuality { Off, Low, High }

/// <summary>
/// How real the world looks, on top of any level: like a pack of shaders that is laid over the game. Off is the game as it is without it,
/// to the last pixel. Every step has all that the steps below it have, see docs/realism.md.
/// </summary>
public enum Realism { Off, Light, Medium, High, Extreme }

/// <summary>How the finished picture is coloured. Neutral changes nothing.</summary>
public enum ColourLook { Neutral, Warm, Cold, Film, Faded }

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

    // ---- On top of all that

    /// <summary>Belongs to no level, so that each of them can be had with and without it.</summary>
    public Realism Realism { get; init; }

    /// <summary>A strong sun, dark shade and full colours.</summary>
    [JsonIgnore]
    public bool HasStrongLight => Light && Realism >= Realism.Light;
    [JsonIgnore]
    public bool HasRelief => Relief || Realism >= Realism.Medium;
    [JsonIgnore]
    public bool HasGloss => Gloss || Realism >= Realism.Medium;
    [JsonIgnore]
    public bool HasTranslucency => Translucency || Realism >= Realism.Medium;
    [JsonIgnore]
    public FineShade ShadeInCorners => Realism >= Realism.Medium && FineShade == FineShade.Off ? FineShade.Fine : FineShade;
    [JsonIgnore]
    public Reflections ReflectionsShown => Realism == Realism.Extreme ? Reflections.Everything : Reflections;
    [JsonIgnore]
    public EffectQuality SoftShadowsShown => Realism == Realism.Extreme ? EffectQuality.High : SoftShadows;
    [JsonIgnore]
    public EffectQuality VolumetricLightShown => Realism == Realism.Extreme && VolumetricLight == EffectQuality.Off ? EffectQuality.Low : VolumetricLight;
    /// <summary>Clean paint of a vehicle mirrors the sky.</summary>
    [JsonIgnore]
    public bool HasShinyPaint => Realism >= Realism.Medium;
    /// <summary>The sides of old vehicles are not perfectly even, see <see cref="SheetMetal"/>.</summary>
    [JsonIgnore]
    public bool HasUnevenMetal => Wear && Realism >= Realism.High;
    /// <summary>Sleepers and loose stones throw shadows.</summary>
    [JsonIgnore]
    public bool HasTrackShadows => Track && Realism >= Realism.Medium;
    /// <summary>Ballast of stones that lie in front of each other, and more loose ones on it.</summary>
    [JsonIgnore]
    public bool HasDeepBallast => Track && Realism >= Realism.High;
    /// <summary>Ground with humps, lush and dry places and bare earth instead of one even green.</summary>
    [JsonIgnore]
    public bool HasWildGround => Ground && Realism >= Realism.High;
    /// <summary>Metres around the camera in which blades of grass stand, or 0.</summary>
    [JsonIgnore]
    public double GrassReach => !Ground || TreeDensity == 0 ? 0 : Realism switch { Realism.High => 45, Realism.Extreme => 70, _ => 0 };
    /// <summary>Windows that lie in the wall with rooms behind them, and houses with chimneys, gutters, dormers and balconies.</summary>
    [JsonIgnore]
    public bool HasDeepHouses => Buildings && Realism >= Realism.High;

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
    /// <summary>Percent of the pixels of the screen along each side that the world is drawn with, or 0 to take what the graphics card can do. Writing and buttons always have all.</summary>
    public int Resolution { get; init; }
    /// <summary>Which list of levels the settings were stored with. Up to 1 the two highest levels were needlessly expensive.</summary>
    public int Edition { get; init; } = NewestEdition;
    private const int NewestEdition = 2;

    // ---- Newer effects. All of them are off in the levels up to Ultra, which look as they always did.

    /// <summary>Normal maps where the simple surfaces are flat: joints of bricks, tiles, plaster, stones and grass from further away.</summary>
    public bool Relief { get; init; }
    /// <summary>Roughness maps where the simple surfaces have the same gloss everywhere.</summary>
    public bool Gloss { get; init; }
    public FineShade FineShade { get; init; }
    public SkyPicture Sky { get; init; }
    /// <summary>Shadows that get softer with the distance from what throws them.</summary>
    public EffectQuality SoftShadows { get; init; }
    public Reflections Reflections { get; init; }
    /// <summary>The sun shines through leaves and grass.</summary>
    public bool Translucency { get; init; }
    /// <summary>Exhaust, brake dust, sparks and leaves in the wake.</summary>
    public EffectQuality Particles { get; init; }
    /// <summary>Haze in which the sun draws rays.</summary>
    public EffectQuality VolumetricLight { get; init; }
    /// <summary>How strongly the landscape is blurred when the train is fast, in percent. 0 is off, as in every level. See <see cref="Shutter"/>.</summary>
    public int MotionBlur { get; init; }
    public ColourLook Colours { get; init; }

    /// <summary>These settings with all newer effects off.</summary>
    public GraphicsSettings WithoutEffects() => this with
    {
        Relief = false,
        Gloss = false,
        FineShade = FineShade.Off,
        Sky = SkyPicture.Standard,
        SoftShadows = EffectQuality.Off,
        Reflections = Reflections.Off,
        Translucency = false,
        Particles = EffectQuality.Off,
        VolumetricLight = EffectQuality.Off,
        MotionBlur = 0,
        Colours = ColourLook.Neutral,
    };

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
        GraphicsPreset.Ultra => Detailed with { ModelDetail = ModelDetail.Ultra, ViewDistance = 4000, Shadows = ShadowQuality.High, AmbientOcclusion = true, AntiAliasing = 4 },
        _ => Of(GraphicsPreset.Ultra) with
        {
            Relief = true,
            Gloss = true,
            FineShade = FineShade.Fine,
            Sky = SkyPicture.Sharp,
            SoftShadows = EffectQuality.High,
            Reflections = Reflections.Everything,
            Translucency = true,
            Particles = EffectQuality.High,
            VolumetricLight = EffectQuality.High,
        },
    };

    /// <summary>The level that these settings are, or null if the player has changed something. VSync and realism belong to none.</summary>
    [JsonIgnore]
    public GraphicsPreset? Preset
    {
        get
        {
            foreach (var preset in Enum.GetValues<GraphicsPreset>())
                if (Of(preset) with { VSync = VSync, Realism = Realism, Resolution = Resolution } == this) return preset;
            return null;
        }
    }

    // ---- Storage

    private static readonly JsonSerializerOptions Options = new()
    {
        TypeInfoResolver = CoreJson.Default,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters = { CoreJson.Named<ModelDetail>(), CoreJson.Named<TextureSize>(), CoreJson.Named<ShadowQuality>(),
            CoreJson.Named<FineShade>(), CoreJson.Named<SkyPicture>(), CoreJson.Named<Reflections>(), CoreJson.Named<EffectQuality>(), CoreJson.Named<ColourLook>(), CoreJson.Named<Realism>() },
    };

    public string ToJson() => JsonSerializer.Serialize(this, Options.Of<GraphicsSettings>());

    /// <summary>Settings of an older or newer version keep what is known; numbers that make no sense are corrected.</summary>
    public static GraphicsSettings FromJson(string json)
    {
        var read = JsonSerializer.Deserialize(json, Options.Of<GraphicsSettings>()) ?? throw new JsonException("Empty graphics settings.");
        // Settings from before there was any wear: whoever had chosen the plain look keeps it.
        if (!json.Contains("\"wear\"", StringComparison.Ordinal)) read = read with { Wear = read.AnyDetail };
        if (!json.Contains("\"edition\"", StringComparison.Ordinal) && read.AntiAliasing == 8)
        {
            // Whoever had chosen one of the two highest levels gets what it is now, and not what it was.
            var now = read with { AntiAliasing = 4, FineShade = read.FineShade == FineShade.Bounce ? FineShade.Fine : read.FineShade };
            if ((now with { MotionBlur = 0 }).Preset is not null) read = now;
        }
        return read with
        {
            Edition = NewestEdition,
            Resolution = read.Resolution <= 0 ? 0 : Math.Clamp(read.Resolution, 50, 100),
            ViewDistance = Math.Clamp(read.ViewDistance, 500, 6000),
            TreeDensity = Math.Clamp(read.TreeDensity, 0, 100),
            AntiAliasing = read.AntiAliasing switch { >= 8 => 8, >= 4 => 4, >= 2 => 2, _ => 0 },
            MotionBlur = Math.Clamp(read.MotionBlur, 0, 100),
        };
    }
}
