using System.Text.Json;
using Weltgleis.Core;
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

    /// <summary>Where the list of scenery packs and the packs themselves are, with a slash at the end.</summary>
    public string Packs { get; init; } = "https://github.com/LetsPlaySimi/weltgleis-world/releases/download/packs/";
    /// <summary>The repository on GitHub that takes new packs.</summary>
    public string PacksRepository { get; init; } = "LetsPlaySimi/weltgleis-world";
    /// <summary>Where the list of vehicles and the vehicles themselves are, with a slash at the end.</summary>
    public string Trains { get; init; } = "https://github.com/LetsPlaySimi/weltgleis-trains/releases/download/trains/";
    /// <summary>
    /// The public number of the game at GitHub for signing in with a code. Empty until it is registered; then only the
    /// sign-in of the GitHub command line tool can be used.
    /// </summary>
    public string GitHubClient { get; init; } = "";

    public static ServiceAddresses FromJson(string json) =>
        JsonSerializer.Deserialize(json, Options.Of<ServiceAddresses>()) ?? new();

    private static readonly JsonSerializerOptions Options = new()
    {
        TypeInfoResolver = GeoJson.Default,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };
}
