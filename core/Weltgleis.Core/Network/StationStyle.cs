using System.Text.Json;
using System.Text.Json.Serialization;

namespace Weltgleis.Core.Network;

/// <summary>Colours of a sign as "#rrggbb".</summary>
public sealed record SignStyle(string Background, string Text);

/// <summary>How the stations of some countries look, as data. See docs/route-format.md.</summary>
public sealed record StationStyle
{
    public const int CurrentFormat = 1;

    public required int Format { get; init; }
    public required string Name { get; init; }
    /// <summary>ISO 3166-1 codes of two letters.</summary>
    public required string[] Countries { get; init; }
    /// <summary>Metres above the rails where the map does not say.</summary>
    public required double PlatformHeight { get; init; }
    /// <summary>The signs with the name of the station, or null for none.</summary>
    public SignStyle? Sign { get; init; }

    /// <summary>For countries nobody has described yet. A height in the middle of what is usual in Europe (estimate).</summary>
    public static StationStyle Default { get; } = new()
    {
        Format = CurrentFormat,
        Name = "Default",
        Countries = [],
        PlatformHeight = 0.55,
    };

    private static readonly JsonSerializerOptions Options = new()
    {
        TypeInfoResolver = CoreJson.Default,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    public static StationStyle FromJson(string json)
    {
        var style = JsonSerializer.Deserialize(json, Options.Of<StationStyle>()) ?? throw new JsonException("Empty station style.");
        return style.Format == CurrentFormat ? style : throw new JsonException($"Unsupported station style format {style.Format}.");
    }

    public static StationStyle For(string country, IEnumerable<StationStyle> styles) =>
        styles.FirstOrDefault(s => s.Countries.Contains(country)) ?? Default;
}
