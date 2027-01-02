using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using Weltgleis.Core.Cabin;
using Weltgleis.Core.Looks;
using Weltgleis.Core.Network;
using Weltgleis.Core.Signalling;
using Weltgleis.Core.Simulation;
using Weltgleis.Core.Terrain;
using Weltgleis.Core.Vehicles;
using Weltgleis.Geo;
using Weltgleis.Geo.Packs;
using Weltgleis.Geo.Trains;
using Weltgleis.Game.Sound;
using Weltgleis.Game.Trains;

namespace Weltgleis.Game;

/// <summary>Everything the game can read: what comes with it, and what the player downloaded and made.</summary>
public sealed class Library
{
    /// <summary>A route in the main menu.</summary>
    public sealed record Entry(string Id, string Name, string Details);

    private readonly string _overrides = User("overrides");
    private readonly OverviewStore _overview = new(User("overview"));

    public RouteStore Routes { get; } = new(User("routes"));
    public SectionStore Sections { get; } = new(User("network"), User("cache/dem"));
    public ServiceAddresses Addresses { get; } = LoadAddresses();
    public MapTiles Tiles { get; }
    public PackStore Packs { get; } = new(User("packs"), User("projects"));
    /// <summary>Own vehicles are in my-vehicles, or in the folder after --vehicles.</summary>
    public TrainStore Trains { get; } = new(User("trains"), Main.Option("--vehicles") ?? User("my-vehicles"));
    public VehicleModels Models { get; } = new();
    public SidePictures Pictures { get; } = new();
    public SoundFiles Sounds { get; } = new();

    public Library() => Tiles = new MapTiles(User("cache/map"), Addresses.MapTiles);

    private static string User(string path) => ProjectSettings.GlobalizePath("user://" + path);

    // ---- Routes

    public IReadOnlyList<Entry> List() => Routes.List().Select(r => new Entry(r.Id, r.Name, $"{r.Length / 1000:0.0} km")).ToList();

    public bool Contains(string id) => Routes.Contains(id);

    /// <summary>Reads a route. Takes seconds for long ones.</summary>
    /// <param name="progress">Told how far it is, from 0 to 1.</param>
    internal RouteWorld Read(string id, NetworkData network, Action<double> progress)
    {
        var (terrain, scenery) = (Routes.LoadTerrain(id), Routes.LoadScenery(id));
        progress(0.2);
        var packs = Packs.For(network, problem => GD.PushWarning(problem));
        return RouteWorld.Open(network, terrain, scenery, packs);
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

    /// <summary>The network of a route with the corrections on this computer.</summary>
    public NetworkData LoadNetwork(string id)
    {
        var data = Routes.LoadNetwork(id);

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

    // ---- Vehicles

    /// <summary>Everything that a train can be made of: the downloaded vehicles, and the plain ones that come with the game.</summary>
    public IReadOnlyList<StockVehicle> Stock() => [.. Trains.Vehicles(problem => GD.PushWarning(problem)), .. TestVehicles.Value];

    /// <summary>What brings the vehicles up to date since the game was started. Null if there was nothing to do, or once the player knows how it ended.</summary>
    public Job? TrainUpdate { get; set; }

    /// <summary>Brings the downloaded vehicles up to date in the background. Without a connection they stay as they are.</summary>
    public void UpdateTrains()
    {
        if (Trains.IsEmpty) return;
        TrainUpdate = Job.Start(async (progress, cancel) =>
        {
            using var downloader = new TrainDownloader(Trains, Addresses);
            return NewsOf(await downloader.UpdateAsync(progress, cancel) ?? []);
        });
    }

    /// <summary>What to tell the player about vehicles that are newer now.</summary>
    internal static string NewsOf(IReadOnlyList<string> updated) => updated.Count == 0 ? "" : $"Brought up to date: {string.Join(", ", updated)}.";

    /// <summary>What the signs of the train say. "--line" and "--destination" replace it for one start.</summary>
    public TrainService Service => new TrainService(Main.Option("--line") ?? Trains.Service.Line, Main.Option("--destination") ?? Trains.Service.Destination).Tidy();

    /// <summary>The vehicles of a planned train, without those that are not on this computer any more.</summary>
    public IReadOnlyList<Carriage> Find(IReadOnlyList<PlannedVehicle> plan)
    {
        var stock = plan.Count == 0 ? [] : Stock();
        return plan.Select(p => stock.FirstOrDefault(v => v.Info.Id == p.Vehicle) is { } vehicle && vehicle.Liveries.FirstOrDefault(l => l.Info.Id == p.Livery) is { } livery
            ? new Carriage(vehicle, livery, p.Turned) : null).OfType<Carriage>().ToArray();
    }

    /// <summary>A train that is always there.</summary>
    public IReadOnlyList<Carriage> TestTrain(bool diesel, int coaches) =>
        new[] { diesel ? "test-diesel" : "test-locomotive" }.Concat(Enumerable.Repeat("test-coach", coaches))
            .Select(id => TestVehicles.Value.First(v => v.Info.Id == id)).Select(v => new Carriage(v, v.Liveries[0])).ToArray();

    private static readonly Lazy<IReadOnlyList<StockVehicle>> TestVehicles = new(() => new[]
    {
        ("test-locomotive", VehicleKind.Locomotive, "#bf1f1a"), ("test-diesel", VehicleKind.Locomotive, "#c97b1c"),
        ("test-coach", VehicleKind.Coach, "#264d99"), ("test-freight-wagon", VehicleKind.Wagon, "#7a4a32"),
    }.Select(v =>
    {
        var (id, kind, colour) = v;
        var definition = VehicleDefinition.FromJson(Text($"vehicles.{id}.json"));
        string[] authors = ["Weltgleis"];
        const string license = "CC-BY-SA-4.0";
        return new StockVehicle(
            new() { Format = VehicleInfo.CurrentFormat, Id = id, Name = definition.Name, Description = "Comes with the game", Kind = kind, Authors = authors, License = license }, definition,
            [new(new() { Format = VehicleInfo.CurrentFormat, Id = "plain", Name = "Plain", Authors = authors, License = license, Paint = new() { Body = colour, Roof = "#6b7075" } }, null)], null);
    }).ToArray());

    // ---- Cabs

    public static CabDefinition PlainCab() => CabDefinition.FromJson(Text("cabs.plain.json"));

    /// <summary>What the parts of the cab of a vehicle do, or null if nobody has said that.</summary>
    public static CabDefinition? Cab(Carriage carriage)
    {
        if (carriage.Vehicle.Folder is not { } folder || Path.Combine(folder, CabDefinition.FileName) is var file && !File.Exists(file)) return null;
        try
        {
            var cab = CabDefinition.FromJson(File.ReadAllText(file));
            if (cab.Problems() is not [var problem, ..]) return cab.In(carriage.Livery.Info.Language);
            GD.PushWarning($"{file}: {problem}");
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            GD.PushWarning($"{file}: {e.Message}");
        }
        return null;
    }

    /// <summary>The pictures that the screens of a cab show, by their names in its description.</summary>
    public static IReadOnlyDictionary<string, Texture2D> CabPictures(Carriage carriage, CabDefinition cab) => cab.Pictures()
        .Select(p => (Name: p, Image: VehicleModels.Picture(Path.Combine(carriage.Vehicle.Folder!, p)))).Where(p => p.Image is not null)
        .ToDictionary(p => p.Name, p => (Texture2D)ImageTexture.CreateFromImage(p.Image!));

    // ---- Sounds

    /// <summary>The description of the sounds that all vehicles have in common.</summary>
    internal static string SoundsOfAll() => Text("sounds.json");

    // ---- Signals and looks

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

    private static IReadOnlyList<LookStyle>? _looks;

    public static IReadOnlyList<LookStyle> LoadLooks() => _looks ??= typeof(Library).Assembly.GetManifestResourceNames()
        .Where(n => n.StartsWith("looks."))
        .Order(StringComparer.Ordinal)
        .Select(n => LookStyle.FromJson(Text(n)))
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
