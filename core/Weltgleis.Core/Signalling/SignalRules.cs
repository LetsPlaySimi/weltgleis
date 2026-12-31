using System.Text.Json;
using System.Text.Json.Serialization;

namespace Weltgleis.Core.Signalling;

/// <summary>What a signal tells the driver, independent of any country's signal system.</summary>
public enum Indication { Stop, Slow, Proceed }

/// <summary>One lamp of a lit aspect. X and Y place it on the signal head in units of the lamp spacing.</summary>
public sealed record Lamp(string Colour, double X = 0, double Y = 0, bool Blinking = false);

/// <summary>
/// A picture a signal can show. Own is what this signal says, Next what the following main signal says; a
/// condition that is left out always holds. The first matching aspect of a list wins.
/// </summary>
public sealed record AspectRule(string Name, Lamp[] Lamps, Indication? Own = null, Indication? Next = null);
/// <summary>A sign or a small display carrying a speed. Shape is "square" or "triangle".</summary>
public sealed record BoardStyle(string Shape, string Background, string Text);

/// <summary>
/// A kind of signal: either lamps with aspects, or a board. A shunting signal stops trains too, but does not end
/// a block. WithSignal marks boards whose speed is part of what the main signal on the same mast says; other
/// boards stand for themselves. Key is the OpenStreetMap key that the type belongs to, for example "main", and Title what
/// the editor calls it; types without them cannot be chosen there.
/// </summary>
public sealed record SignalType(AspectRule[]? Aspects = null, BoardStyle? Board = null, bool Shunting = false,
    bool WithSignal = false, string? Key = null, string? Title = null);

/// <summary>
/// The signals of one country as data, see docs/signals.md. Types are keyed by the OpenStreetMap value, for
/// example "DE-ESO:ks".
/// </summary>
public sealed record SignalRules
{
    public const int CurrentFormat = 1;

    public required int Format { get; init; }
    public required string Name { get; init; }
    /// <summary>Speed over a diverging switch where the signal does not name one, km/h.</summary>
    public required double SlowSpeedKmh { get; init; }
    /// <summary>One digit on a speed board stands for this many km/h.</summary>
    public required double DigitUnitKmh { get; init; }
    public required Dictionary<string, SignalType> Types { get; init; }

    private static readonly JsonSerializerOptions Options = new()
    {
        TypeInfoResolver = CoreJson.Default,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { CoreJson.Named<Indication>(allowNumbers: true) },
    };

    public static SignalRules FromJson(string json)
    {
        var rules = JsonSerializer.Deserialize(json, Options.Of<SignalRules>()) ?? throw new JsonException("Empty signal rules.");
        return rules.Format == CurrentFormat ? rules : throw new JsonException($"Unsupported signal rules format {rules.Format}.");
    }

    /// <summary>Several countries at once: all their types; speeds and digits are those of the first.</summary>
    public static SignalRules Combine(IReadOnlyList<SignalRules> rules) => rules[0] with
    {
        Types = rules.SelectMany(r => r.Types).GroupBy(t => t.Key).ToDictionary(g => g.Key, g => g.First().Value),
    };
}
