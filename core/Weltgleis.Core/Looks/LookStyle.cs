using System.Text.Json;
using System.Text.Json.Serialization;
using Weltgleis.Core.Terrain;

namespace Weltgleis.Core.Looks;

/// <summary>A way to make the ground of a platform. Lengths in metres.</summary>
public sealed record PavingStyle
{
    public required string Name { get; init; }
    /// <summary>"asphalt", "bond" (rows moved by half a stone) or "grid".</summary>
    public required string Pattern { get; init; }
    public double Length { get; init; } = 1;
    public double Width { get; init; } = 1;
    public double Joint { get; init; }
    public required double Weight { get; init; }
    public required string[] Colours { get; init; }
}

public sealed record WaitingLineStyle(double Distance, double Width);

public sealed record PlatformLook
{
    public required PavingStyle[] Pavings { get; init; }
    /// <summary>Width of the line along the very edge, 0 for none.</summary>
    public double EdgeLine { get; init; }
    public WaitingLineStyle? WaitingLine { get; init; }
    /// <summary>The share of stations with stripes between both lines.</summary>
    public double Hatched { get; init; }
}

/// <summary>The share of tracks that still have wooden sleepers.</summary>
public sealed record SleeperStyle(double WoodOnMainTracks, double WoodOnSidings);

/// <param name="Form">"batten", "lattice", "concrete" or "beam".</param>
public sealed record MastStyle(string Form, double Weight, bool Rusty = false);

/// <summary>Where a lamp of an aspect is on the shield of a signal.</summary>
/// <param name="Colour">Together with X and Y this names the lamp in the signal rules.</param>
/// <param name="At">Metres to the right of the middle of the shield and above it.</param>
/// <param name="Radius">Of the lens, in metres.</param>
public sealed record LampPlace(string Colour, double[] At, double X = 0, double Y = 0, double Radius = 0.068);

/// <summary>The sheet that carries the lamps of a kind of signal. Lengths in metres.</summary>
public sealed record ShieldStyle
{
    public required double Width { get; init; }
    public required double Height { get; init; }
    /// <summary>What is cut off the upper corners, and off the lower ones.</summary>
    public double CutTop { get; init; }
    public double CutBottom { get; init; }
    public required LampPlace[] Lamps { get; init; }
    /// <summary>Lamps that the rules do not know, so that they are always dark: right, up and radius of each.</summary>
    public double[][] Dark { get; init; } = [];
    /// <summary>Whether the mast has a plate that says what to do when the signal stays at stop.</summary>
    public bool MastPlate { get; init; }
}

/// <summary>One colour of a painted plate, from the bottom up.</summary>
public sealed record Stripe(string Colour, double Height);

public sealed record SignalLook
{
    /// <summary>By the type in the signal rules, for example "DE-ESO:hp".</summary>
    public required Dictionary<string, ShieldStyle> Shields { get; init; }
    public Stripe[] MastPlate { get; init; } = [];
}

/// <summary>What things beside the line look like in some countries. Stored under content/looks.</summary>
public sealed record LookStyle
{
    public const int CurrentFormat = 1;

    public required int Format { get; init; }
    public required string Name { get; init; }
    /// <summary>ISO 3166-1 codes of two letters.</summary>
    public required string[] Countries { get; init; }
    public required PlatformLook Platform { get; init; }
    public required SleeperStyle Sleepers { get; init; }
    public required MastStyle[] Masts { get; init; }
    public required TreeStyle[] Trees { get; init; }
    public required SignalLook Signals { get; init; }

    private static readonly JsonSerializerOptions Options = new()
    {
        TypeInfoResolver = CoreJson.Default,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { CoreJson.Named<PlantKind>(allowNumbers: true) },
    };

    public static LookStyle FromJson(string json)
    {
        var style = JsonSerializer.Deserialize(json, Options.Of<LookStyle>()) ?? throw new JsonException("Empty look style.");
        return style.Format == CurrentFormat ? style : throw new JsonException($"Unsupported look style format {style.Format}.");
    }

    /// <summary>The style of a country, or the first one, because a route has to look like something.</summary>
    public static LookStyle For(string country, IReadOnlyList<LookStyle> styles) =>
        styles.FirstOrDefault(s => s.Countries.Contains(country)) ?? styles[0];
}
