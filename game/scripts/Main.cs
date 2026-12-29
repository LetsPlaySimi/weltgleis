using System;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Threading.Tasks;
using Godot;
using Weltgleis.Api;
using Weltgleis.Core.Network;
using Weltgleis.Core.Signalling;
using Weltgleis.Core.Simulation;
using Weltgleis.Core.Terrain;
using Weltgleis.Core.Track;
using Weltgleis.Core.Variables;
using Weltgleis.Core.Vehicles;
using Weltgleis.Geo;

namespace Weltgleis.Game;

/// <summary>
/// Test drive: builds the line and the box train, runs the simulation and connects input, cameras,
/// displays and the API to it. Options after "--": --coaches N, --test-track, --lan, --port N,
/// --screenshots DIR, --route ID. F2 switches between the real line and the test track, F3 to the next route,
/// F4 opens the world map.
/// The number keys restart with that many coaches.
/// </summary>
public partial class Main : Node3D
{
    // Stays the same when the scene restarts, so a paired device can reconnect.
    private static readonly string PairingCode = ApiServer.NewPairingCode();

    // Chosen with the number keys, kept when the scene restarts.
    private static int? _coachCount;

    // Chosen with V; null takes the electric locomotive wherever there is an overhead line all the way.
    private static bool? _diesel;

    // Chosen with F3 or --route; kept when the scene restarts.
    private static string? _routeId;
    private static bool? _useTestTrack;
    private static bool _worldSeen;
    // Read once per route; restarting the scene reuses them.
    private static TrackGraph? _graph;
    private static TerrainGrid? _terrain;

    // Routes made on this computer, and what was downloaded for them.
    private static readonly RouteStore Made = new(ProjectSettings.GlobalizePath("user://routes"));
    private static readonly string Cache = ProjectSettings.GlobalizePath("user://cache");
    private const string FirstRoute = "de-moenchengladbach-rheydt";

    private TrackLayout? _testTrack;
    private RouteLine? _route;
    private Interlocking? _signals;
    private MapView? _map;
    private WorldMap _world = null!;
    private readonly VariableRegistry _registry = new();
    private TrainSimulation _train = null!;
    private TrainView _trainView = null!;
    private CameraRig _cameras = null!;
    private Hud _hud = null!;
    private Controls _controls = null!;
    private ApiServer? _api;

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        string? Option(string name) =>
            Array.IndexOf(args, name) is var i and >= 0 && i + 1 < args.Length ? args[i + 1] : null;

        var coaches = _coachCount ??= int.TryParse(Option("--coaches"), out var n) ? Math.Clamp(n, 0, 8) : 0;
        ILine line;
        if (_useTestTrack ??= args.Contains("--test-track"))
            line = _testTrack = TrackLayout.TestTrack();
        else
        {
            _routeId ??= Option("--route") is { } wanted && Routes().Contains(wanted) ? wanted : FirstRoute;
            if (_graph is null || _terrain is null) Open(_routeId);
            line = _route = RouteLine.Between(_graph!);
        }

        var diesel = _diesel ?? _route?.HasCatenary() == false;
        var consist = new[] { Load(diesel ? "test-diesel" : "test-locomotive") }
            .Concat(Enumerable.Repeat(Load("test-coach"), coaches)).ToArray();
        var length = consist.Sum(v => v.Length);
        // Centred at the start station.
        _train = new TrainSimulation(consist, line, Math.Max((_route?.Origin ?? 0) + length / 2, length + 10));
        _train.Controls.Reverser = 1;

        TrainVariables.Register(_registry, _train);
        if (_testTrack is not null)
        {
            TrackVariables.Register(_registry, _testTrack, _train);
            _registry.Add(new Variable("track.stop.distance", VariableKind.Number, "m",
                () => TrackView.NextStop(_testTrack, _train.Position) - _train.Position));
            AddChild(new TrackView(_testTrack));
        }
        else
        {
            RouteVariables.Register(_registry, _route!, _train);
            var rules = LoadSignalRules();
            _signals = new Interlocking(_route!, rules);
            SignalVariables.Register(_registry, _signals, _train);
            UpdateSignals();
            AddChild(new NetworkView(_route!, _train, _terrain!));
            AddChild(new SignalView(_signals, rules));
        }

        AddChild(_trainView = new TrainView(_train, line));
        AddChild(_cameras = new CameraRig(_trainView));
        AddChild(_hud = new Hud(_registry, _train, _route, _signals));
        if (_route is not null) _hud.AddChild(_map = new MapView(_route, _train, _registry, _signals!));
        _hud.AddChild(_world = new WorldMap(Made, Cache, LoadAddresses(),
            BuiltInRoutes().Select(id => new WorldMap.BuiltIn(id, RouteName(id))).ToList(), _testTrack is null ? _routeId! : "",
            id => _ = Drive(id)));
        RegisterDownload();
        AddChild(_controls = new Controls(_registry, _cameras, _hud, new Controls.Actions(
            SetCoaches: count =>
            {
                _coachCount = count;
                GetTree().ReloadCurrentScene();
            },
            ChangeLocomotive: () =>
            {
                _diesel = !diesel;
                GetTree().ReloadCurrentScene();
            },
            ToggleLine: () =>
            {
                _useTestTrack = _testTrack is null;
                GetTree().ReloadCurrentScene();
            },
            ToggleMap: () => _map?.Toggle(),
            HoldNextSignal: () =>
            {
                if (_signals?.NextMain(_train.Position) is not { } signal) return;
                var hold = _registry[$"world.signal.{signal.Data.Id}.hold"];
                hold.TryWrite(1 - hold.Value);
            },
            NextRoute: () =>
            {
                var routes = Routes();
                _routeId = routes[(Array.IndexOf(routes, _routeId) + 1) % routes.Length];
                (_graph, _terrain, _useTestTrack) = (null, null, false);
                GetTree().ReloadCurrentScene();
            },
            ToggleWorld: () =>
            {
                if (_route?.Graph.Data is { } data && !_worldSeen) WorldMap.LookAt(new(data.OriginLatitude, data.OriginLongitude), 11);
                _worldSeen = true;
                _world.Toggle();
            })));

        var lan = args.Contains("--lan");
        try
        {
            _api = new ApiServer(_registry, int.TryParse(Option("--port"), out var port) ? port : 8470, lan, PairingCode);
            var address = $"http://localhost:{_api.Port}";
            if (lan)
            {
                var ip = IP.GetLocalAddresses().FirstOrDefault(a =>
                    a.StartsWith("192.168.") || a.StartsWith("10.") || a.StartsWith("172."));
                address = $"http://{ip ?? "<this computer>"}:{_api.Port}/?code={_api.PairingCode}";
            }
            _hud.Address = address;
            GD.Print($"Remote cab: {address}");
        }
        catch (SocketException e)
        {
            GD.PushWarning($"The API could not start: {e.Message}");
        }

        GD.Print("Weltgleis started."); // the export check in CI looks for this line

        if (Option("--screenshots") is { } directory) _ = TakeScreenshots(directory);
    }

    public override void _Process(double delta)
    {
        // The train waits while the player looks at the world map.
        if (!_world.Visible)
        {
            _controls.Update(delta);
            // A stalled frame must not make the train jump.
            _train.Advance(Math.Min(delta, 0.1));
        }

        UpdateSignals();
        _api?.Pump();
        _trainView.Update(delta);
        _cameras.Update(delta);
        _hud.Update();
    }

    public override void _ExitTree() => _api?.Dispose();

    private void UpdateSignals() => _signals?.Update(_train.Position, _route!.Destination + _train.Length / 2);

    private static SignalRules LoadSignalRules() => SignalRules.Combine(typeof(Main).Assembly.GetManifestResourceNames()
        .Where(n => n.StartsWith("signals."))
        .Order(StringComparer.Ordinal)
        .Select(n => SignalRules.FromJson(Resource(n)!))
        .ToArray());

    private static string? Resource(string name)
    {
        using var stream = typeof(Main).Assembly.GetManifestResourceStream(name);
        if (stream is null) return null;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static VehicleDefinition Load(string name) =>
        VehicleDefinition.FromJson(Resource($"vehicles.{name}.json") ?? throw new FileNotFoundException(name));

    /// <summary>The ids of the routes in the game, in alphabetical order.</summary>
    private static string[] BuiltInRoutes() => typeof(Main).Assembly.GetManifestResourceNames()
        .Where(n => n.StartsWith("routes.") && n.EndsWith(".json"))
        .Select(n => n["routes.".Length..^".json".Length])
        .Order(StringComparer.Ordinal)
        .ToArray();

    private static string[] Routes() => [.. BuiltInRoutes(), .. Made.List().Select(r => r.Id)];

    private static string RouteName(string id)
    {
        using var stream = typeof(Main).Assembly.GetManifestResourceStream($"routes.{id}.json")!;
        using var document = System.Text.Json.JsonDocument.Parse(stream);
        return document.RootElement.GetProperty("name").GetString()!;
    }

    /// <summary>Reads a route. If a downloaded one is broken, the first built-in one takes its place.</summary>
    private static void Open(string id)
    {
        try
        {
            (_graph, _terrain) = Read(id);
            _routeId = id;
        }
        catch (Exception e) when (id != FirstRoute)
        {
            GD.PushWarning($"Cannot open {id}: {e.Message}");
            Open(FirstRoute);
        }
    }

    private static (TrackGraph, TerrainGrid) Read(string id)
    {
        var graph = new TrackGraph(LoadNetwork(id));
        if (Made.Contains(id)) return (graph, Made.LoadTerrain(id));
        using var stream = typeof(Main).Assembly.GetManifestResourceStream($"terrain.{id}") ?? throw new FileNotFoundException(id);
        return (graph, TerrainGrid.Read(stream));
    }

    /// <summary>Changes to another route. Large ones take seconds to read, so that happens in the background.</summary>
    private async Task Drive(string id)
    {
        try
        {
            var (graph, terrain) = await Task.Run(() => Read(id));
            (_graph, _terrain, _routeId, _useTestTrack) = (graph, terrain, id, false);
            GetTree().ReloadCurrentScene();
        }
        catch (Exception e)
        {
            GD.PushWarning($"Cannot open {id}: {e.Message}");
        }
    }

    /// <summary>The servers for map data; user://services.json replaces them.</summary>
    private static ServiceAddresses LoadAddresses()
    {
        var file = ProjectSettings.GlobalizePath("user://services.json");
        if (!File.Exists(file)) return new();
        try
        {
            return ServiceAddresses.FromJson(File.ReadAllText(file));
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or IOException)
        {
            GD.PushWarning($"Ignoring {file}: {e.Message}");
            return new();
        }
    }

    private void RegisterDownload()
    {
        _registry.Add(new Variable("world.download.active", VariableKind.Switch, "",
            () => RouteJob.Current is { IsRunning: true } ? 1 : 0));
        _registry.Add(new Variable("world.download.progress", VariableKind.Number, "",
            () => RouteJob.Current?.Progress.Fraction ?? 0));
    }

    /// <summary>The generated network, then the community corrections, then those on this computer.</summary>
    private static NetworkData LoadNetwork(string id)
    {
        var data = Made.Contains(id) ? Made.LoadNetwork(id)
            : NetworkData.FromJson(Resource($"routes.{id}.json") ?? throw new FileNotFoundException(id));
        if (Resource($"overrides.{id}.json") is { } community)
            data = data.Apply(NetworkOverrides.FromJson(community));

        var local = ProjectSettings.GlobalizePath($"user://overrides/{id}.json");
        if (!File.Exists(local)) return data;
        try
        {
            return data.Apply(NetworkOverrides.FromJson(File.ReadAllText(local)));
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or IOException)
        {
            GD.PushWarning($"Ignoring {local}: {e.Message}");
            return data;
        }
    }

    /// <summary>Drives a little and saves pictures of both cameras, for checking without playing.</summary>
    private async Task TakeScreenshots(string directory)
    {
        async Task Wait(double seconds) =>
            await ToSignal(GetTree().CreateTimer(seconds), SceneTreeTimer.SignalName.Timeout);
        async Task Save(string name)
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            GetViewport().GetTexture().GetImage().SavePng($"{directory}/{name}.png");
        }

        await Wait(1);
        await Save("1-chase-start");
        _train.Controls.CombinedLever = 1;
        await Wait(6);
        await Save("2-chase-driving");
        _cameras.Toggle();
        await Wait(0.5);
        await Save("3-cab-driving");
        // Run on quickly to the switch of the test track, or to the middle of the real line.
        _testTrack?.TrySetSwitch(true, _train.Position);
        var target = _testTrack is null ? (_route!.Origin + _route.Destination) / 2 : _testTrack.SwitchPosition - 60;
        _train.Controls.CombinedLever = 0;
        _train.SetSpeed(60);
        await Wait((target - _train.Position) / 60);
        await Save("4-cab-on-the-way");
        _cameras.Toggle();
        await Wait(0.3);
        await Save("5-chase-on-the-way");
        _map?.Toggle();
        await Wait(0.3);
        await Save("6-map");
        GetTree().Quit();
    }
}
