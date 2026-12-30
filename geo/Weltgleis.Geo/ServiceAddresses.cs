using System.Text.Json;
using System.Text.Json.Serialization;

namespace Weltgleis.Geo;

/// <summary>
/// The servers that data comes from. They are run by volunteers and may move or close, so a file can replace them
/// without a new version of the game. See docs/world.md for the rules of each.
/// </summary>
public sealed record ServiceAddresses
{
    /// <summary>
    /// An Overpass API that welcomes applications. The main one, overpass-api.de, asks them to go elsewhere:
    /// https://wiki.openstreetmap.org/wiki/Overpass_API#Public_Overpass_API_instances
    /// </summary>
    public string Overpass { get; init; } = "https://overpass.private.coffee/api/interpreter";
    /// <summary>Asked when the first one is too busy. Welcomes applications as well.</summary>
    public string OverpassSpare { get; init; } = "https://ovp.dresel.systems/api/interpreter";
    public string MapTiles { get; init; } = "https://tile.openstreetmap.org/{z}/{x}/{y}.png";
    public string Glo30 { get; init; } = "https://copernicus-dem-30m.s3.amazonaws.com/";

    public static ServiceAddresses FromJson(string json) =>
        JsonSerializer.Deserialize<ServiceAddresses>(json, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        }) ?? new();
}
