using System.Text.Json;
using Weltgleis.Core.Protection;
using Weltgleis.Core.Timetables;

namespace Weltgleis.Core.Interface;

/// <summary>The colours of the menus. Light is black and red on white, dark is white and yellow on black.</summary>
public enum Appearance { Light, Dark }

/// <summary>What the game remembers about its menus.</summary>
public sealed record InterfaceSettings
{
    public Appearance Appearance { get; init; }
    /// <summary>What watches the driver, from the next drive on.</summary>
    public ProtectionLevel Protection { get; init; }
    /// <summary>Where the train calls, from the next drive on.</summary>
    public StopPattern Stops { get; init; }
    /// <summary>The route of the last drive, which the menu offers to go on with. Empty before the first one.</summary>
    public string LastRoute { get; init; } = "";

    private static readonly JsonSerializerOptions Options = new()
    {
        TypeInfoResolver = CoreJson.Default,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters = { CoreJson.Named<Appearance>(), CoreJson.Named<ProtectionLevel>(), CoreJson.Named<StopPattern>() },
    };

    public string ToJson() => JsonSerializer.Serialize(this, Options.Of<InterfaceSettings>());

    public static InterfaceSettings FromJson(string json)
    {
        var read = JsonSerializer.Deserialize(json, Options.Of<InterfaceSettings>()) ?? throw new JsonException("Empty interface settings.");
        return read with { LastRoute = read.LastRoute ?? "" };
    }
}
