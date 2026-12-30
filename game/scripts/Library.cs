using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using Weltgleis.Core.Network;
using Weltgleis.Core.Signalling;
using Weltgleis.Core.Terrain;
using Weltgleis.Core.Vehicles;
using Weltgleis.Geo;
using Weltgleis.Geo.Packs;

namespace Weltgleis.Game;

/// <summary>Everything the game can read: what comes with it, and what the player downloaded and made.</summary>
public sealed class Library
{
    /// <summary>A route in the main menu.</summary>
    /// <param name="Made">Whether the player made it, so that it can be deleted.</param>
    public sealed record Entry(string Id, string Name, string Details, bool Made);

    private readonly string _overrides = User("overrides");
    private readonly OverviewStore _overview = new(User("overview"));

    public RouteStore Routes { get; } = new(User("routes"));
    public SectionStore Sections { get; } = new(User("network"), User("cache/dem"));
    public ServiceAddresses Addresses { get; } = LoadAddresses();
    public MapTiles Tiles { get; }
    public PackStore Packs { get; } = new(User("packs"), User("projects"));

    public Library() => Tiles = new MapTiles(User("cache/map"), Addresses.MapTiles);

    private static string User(string path) => ProjectSettings.GlobalizePath("user://" + path);

    // ---- Routes

    public IReadOnlyList<Entry> List() =>
    [
        .. BuiltIn().Select(id => new Entry(id, NameOf(id), "comes with the game", Made: false)),
        .. Routes.List().Select(r => new Entry(r.Id, r.Name, $"{r.Length / 1000:0.0} km", Made: true)),
    ];

    public bool Contains(string id) => BuiltIn().Contains(id) || Routes.Contains(id);

    /// <summary>The ids of the routes in the game, in alphabetical order.</summary>
    private static IEnumerable<string> BuiltIn() => typeof(Library).Assembly.GetManifestResourceNames()
        .Where(n => n.StartsWith("routes.") && n.EndsWith(".json"))
        .Select(n => n["routes.".Length..^".json".Length])
        .Order(StringComparer.Ordinal);

    private static string NameOf(string id)
    {
        using var stream = Stream($"routes.{id}.json");
        using var document = JsonDocument.Parse(stream);
        return document.RootElement.GetProperty("name").GetString()!;
    }

    /// <summary>Reads a route. Takes seconds for long ones.</summary>
    /// <param name="progress">Told how far it is, from 0 to 1.</param>
    internal RouteWorld Read(string id, NetworkData network, Action<double> progress)
    {
        var (terrain, scenery) = LoadLandscape(id);
        progress(0.2);
        var packs = Packs.For(network, problem => GD.PushWarning(problem));
        return RouteWorld.Open(network, terrain, scenery, packs);
    }

    private (TerrainGrid, Scenery) LoadLandscape(string id)
    {
        if (Routes.Contains(id)) return (Routes.LoadTerrain(id), Routes.LoadScenery(id));
        using var terrain = Stream($"terrain.{id}");
        using var scenery = Stream($"scenery.{id}");
        return (TerrainGrid.Read(terrain), Scenery.Read(scenery));
    }

    /// <summary>Brings the packs for some lines onto this computer, unless the player has switched that off.</summary>
    /// <returns>What to tell the player, empty if there was nothing new.</returns>
    public async Task<string> FetchPacksAsync(IReadOnlyList<IEnumerable<GeoPoint>> lines, IProgress<BuildProgress> progress, CancellationToken cancel)
    {
        if (!Packs.Settings.Automatic) return "";
        using var downloader = new PackDownloader(Packs, Addresses);
        await downloader.RefreshAsync(cancel);
        var missing = downloader.Missing(lines);
        await downloader.DownloadAsync(missing, progress, cancel);
        return missing.Count == 0 ? "" : $"Extra scenery: {string.Join(", ", missing.Select(p => p.Name))}.";
    }

    /// <summary>The generated network, then the community corrections, then those on this computer.</summary>
    public NetworkData LoadNetwork(string id)
    {
        var data = Routes.Contains(id) ? Routes.LoadNetwork(id) : NetworkData.FromJson(Text($"routes.{id}.json"));
        if (typeof(Library).Assembly.GetManifestResourceNames().Contains($"overrides.{id}.json"))
            data = data.Apply(NetworkOverrides.FromJson(Text($"overrides.{id}.json")));

        var local = Path.Combine(_overrides, id + ".json");
        if (!File.Exists(local)) return data;
        try
        {
            return data.Apply(NetworkOverrides.FromJson(File.ReadAllText(local)));
        }
        catch (Exception e) when (e is JsonException or IOException)
        {
            GD.PushWarning($"Ignoring {local}: {e.Message}");
            return data;
        }
    }

    // ---- The railway network

    /// <summary>The overview that comes with the game together with what was loaded since. Takes a moment.</summary>
    public RailNetwork LoadOverview()
    {
        var parts = typeof(Library).Assembly.GetManifestResourceNames().Where(n => n.StartsWith("network.")).Select(name =>
        {
            using var stream = Stream(name);
            return RailNetwork.Read(stream);
        }).ToList();
        if (_overview.Load() is { } own) parts.Add(own);
        return RailNetwork.Combine(parts);
    }

    public OverviewStore Overview => _overview;

    // ---- Vehicles and signals

    public static VehicleDefinition Vehicle(string name) => VehicleDefinition.FromJson(Text($"vehicles.{name}.json"));

    public static SignalRules LoadSignalRules() => SignalRules.Combine(typeof(Library).Assembly.GetManifestResourceNames()
        .Where(n => n.StartsWith("signals."))
        .Order(StringComparer.Ordinal)
        .Select(n => SignalRules.FromJson(Text(n)))
        .ToArray());

    public static IReadOnlyList<StationStyle> LoadStationStyles() => typeof(Library).Assembly.GetManifestResourceNames()
        .Where(n => n.StartsWith("stations."))
        .Order(StringComparer.Ordinal)
        .Select(n => StationStyle.FromJson(Text(n)))
        .ToArray();

    private static Stream Stream(string name) =>
        typeof(Library).Assembly.GetManifestResourceStream(name) ?? throw new FileNotFoundException(name);

    private static string Text(string name)
    {
        using var reader = new StreamReader(Stream(name));
        return reader.ReadToEnd();
    }

    /// <summary>The servers for map data; user://services.json replaces them.</summary>
    private static ServiceAddresses LoadAddresses()
    {
        var file = User("services.json");
        if (!File.Exists(file)) return new();
        try
        {
            return ServiceAddresses.FromJson(File.ReadAllText(file));
        }
        catch (Exception e) when (e is JsonException or IOException)
        {
            GD.PushWarning($"Ignoring {file}: {e.Message}");
            return new();
        }
    }
}
