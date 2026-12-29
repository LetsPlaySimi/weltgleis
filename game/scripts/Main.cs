using System;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Threading.Tasks;
using Godot;
using Weltgleis.Api;
using Weltgleis.Core.Simulation;
using Weltgleis.Core.Track;
using Weltgleis.Core.Variables;
using Weltgleis.Core.Vehicles;

namespace Weltgleis.Game;

/// <summary>
/// Test drive: builds the test track and the box train, runs the simulation and connects input, cameras,
/// displays and the API to it. Options after "--": --coaches N, --lan, --port N, --screenshots DIR.
/// The number keys restart with that many coaches.
/// </summary>
public partial class Main : Node3D
{
    // Stays the same when the scene restarts, so a paired device can reconnect.
    private static readonly string PairingCode = ApiServer.NewPairingCode();

    // Chosen with the number keys, kept when the scene restarts.
    private static int? _coachCount;

    private readonly TrackLayout _track = TrackLayout.TestTrack();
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
        var consist = new[] { Load("test-locomotive") }.Concat(Enumerable.Repeat(Load("test-coach"), coaches)).ToArray();
        _train = new TrainSimulation(consist, _track, consist.Sum(v => v.Length) + 10);
        _train.Controls.Reverser = 1;

        TrainVariables.Register(_registry, _train);
        TrackVariables.Register(_registry, _track, _train);
        _registry.Add(new Variable("track.stop.distance", VariableKind.Number, "m",
            () => TrackView.NextStop(_track, _train.Position) - _train.Position));

        AddChild(new TrackView(_track));
        AddChild(_trainView = new TrainView(_train, _track));
        AddChild(_cameras = new CameraRig(_trainView));
        AddChild(_hud = new Hud(_registry, _train));
        AddChild(_controls = new Controls(_registry, _cameras, _hud, count =>
        {
            _coachCount = count;
            GetTree().ReloadCurrentScene();
        }));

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

        if (Option("--screenshots") is { } directory) _ = TakeScreenshots(directory);
    }

    public override void _Process(double delta)
    {
        _controls.Update(delta);
        // A stalled frame must not make the train jump.
        _train.Advance(Math.Min(delta, 0.1));
        _api?.Pump();
        _trainView.Update(delta);
        _cameras.Update(delta);
        _hud.Update();
    }

    public override void _ExitTree() => _api?.Dispose();

    private static VehicleDefinition Load(string name)
    {
        using var stream = typeof(Main).Assembly.GetManifestResourceStream($"vehicles.{name}.json")
            ?? throw new FileNotFoundException(name);
        using var reader = new StreamReader(stream);
        return VehicleDefinition.FromJson(reader.ReadToEnd());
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
        // Jump to the switch, set to diverging, to check the geometry there.
        _track.TrySetSwitch(true, _train.Position);
        _train.Controls.CombinedLever = 0;
        _train.SetSpeed(0);
        _train.Controls.AfbSpeed = 0;
        await Wait(0.2);
        _train.SetSpeed(60);
        await Wait((_track.SwitchPosition - 60 - _train.Position) / 60);
        await Save("4-cab-switch");
        _cameras.Toggle();
        await Wait(0.3);
        await Save("5-chase-switch");
        GetTree().Quit();
    }
}
