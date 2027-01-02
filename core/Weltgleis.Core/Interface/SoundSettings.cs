using System.Text.Json;

namespace Weltgleis.Core.Interface;

/// <summary>How loud things are, from 0 to 100 each.</summary>
public sealed record SoundSettings
{
    public bool Muted { get; init; }
    public int All { get; init; } = 80;
    public int Train { get; init; } = 100;
    public int Surroundings { get; init; } = 100;
    /// <summary>For messages and warning tones.</summary>
    public int Interface { get; init; } = 100;

    private static readonly JsonSerializerOptions Options = new()
    {
        TypeInfoResolver = CoreJson.Default,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    /// <summary>The factor for the amplitude. Half way sounds about half as loud, which is a quarter of the amplitude.</summary>
    public static double GainOf(int volume) => Math.Pow(Math.Clamp(volume, 0, 100) / 100.0, 2);

    public string ToJson() => JsonSerializer.Serialize(this, Options.Of<SoundSettings>());

    public static SoundSettings FromJson(string json)
    {
        var read = JsonSerializer.Deserialize(json, Options.Of<SoundSettings>()) ?? throw new JsonException("Empty sound settings.");
        static int Within(int volume) => Math.Clamp(volume, 0, 100);
        return read with { All = Within(read.All), Train = Within(read.Train), Surroundings = Within(read.Surroundings), Interface = Within(read.Interface) };
    }
}
