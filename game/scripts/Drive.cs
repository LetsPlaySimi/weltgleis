using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Sockets;
using System.Threading.Tasks;
using Godot;
using Weltgleis.Api;
using Weltgleis.Core.Looks;
using Weltgleis.Core.Network;
using Weltgleis.Core.Signalling;
using Weltgleis.Core.Terrain;
using Weltgleis.Core.Simulation;
using Weltgleis.Core.Track;
using Weltgleis.Core.Variables;
using Weltgleis.Game.Driving;
using Weltgleis.Game.Sound;
using Weltgleis.Game.Style;
using Weltgleis.Game.Touch;
using Weltgleis.Game.Trains;
using Weltgleis.Protection.Germany;

namespace Weltgleis.Game;

/// <summary>
/// One drive: puts the train on the line, runs the simulation and connects input, cameras, displays and the API to
/// it. The picture of the line itself is made before, see <see cref="NetworkView"/>.
/// </summary>
public partial class Drive : Node3D
{
    /// <summary>Starting again from the beginning, with the same or another train, and going back to the menu.</summary>
    /// <param name="Edit">Opens the editor at a place.</param>
    public sealed record Actions(Action Restart, Action ChangeTrain, Action Leave, Action<Transform3D> Edit);

    // Stays the same for every drive, so a paired device can reconnect.
    private static readonly string PairingCode = ApiServer.NewPairingCode();

    private readonly TrackGraph _graph;
    private readonly IReadOnlyList<PlatformPiece> _platforms;
    private readonly IReadOnlyList<Carriage> _carriages;
    private readonly VehicleModels _models;
    private readonly SoundFiles _sounds;
    private readonly TrainService _service;
    private readonly Actions _actions;
    private readonly VariableRegistry _registry = new();
    private RouteLine _route = null!;
    private Interlocking _signals = null!;
    private LevelCrossings _crossings = null!;
    private MapView _map = null!;
    private PauseScreen _pause = null!;
    private TrainSimulation _train = null!;
    private TrainView _trainView = null!;
    private CameraRig _cameras = null!;
    private Hud _hud = null!;
    private Controls _controls = null!;
    private ApiServer? _api;
    private TrainParticles? _particles;
    private SoundView? _sound;
    private DriveProgram? _program;
    private readonly WorldOrigin _origin;

    /// <param name="view">The network to drive on, as it is shown.</param>
    /// <param name="service">What the signs of the train say.</param>
    internal Drive(NetworkView view, IReadOnlyList<Carriage> carriages, VehicleModels models, SoundFiles sounds, TrainService service, Actions actions)
    {
        (_graph, _platforms, _carriages, _models, _sounds, _service, _actions) = (view.World.Graph, view.Platforms, carriages, models, sounds, service, actions);
        _origin = new WorldOrigin(view.Frame, view, this);
        // Before everything that looks where the camera is.
        ProcessPriority = -1;
    }

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        _route = RouteLine.Between(_graph);

        var length = _carriages.Sum(c => c.Definition.Length);
        // Centred at the start station.
        _train = new TrainSimulation(_carriages.Select(c => c.Coupled), _route, ViewTour.Ride.At is { } at ? _route.Origin + at : Math.Max(_route.Origin + length / 2, length + 10));
        _train.Controls.Reverser = 1;

        TrainVariables.Register(_registry, _train);
        RouteVariables.Register(_registry, _route, _train);
        _service.Register(_registry, () => _route.StationNear(_route.Destination));
        var rules = Library.LoadSignalRules();
        _signals = new Interlocking(_route, rules);
        SignalVariables.Register(_registry, _signals, _train);
        // Signals are German too. Another country would bring its own module.
        var protection = new GermanProtection(_train, _signals.Signals, Design.Settings.Protection);
        _train.Protection = protection;
        protection.Register(_registry);
        UpdateSignals();
        AddChild(new SignalView(_signals, rules, _graph, _platforms, Library.LoadStationStyles()));
        AddStopBoard(_route);
        _crossings = new LevelCrossings(_route);
        CrossingVariables.Register(_registry, _crossings, _train);
        AddChild(new CrossingView(_crossings, _graph));
        WorldVariables.Register(_registry, () => DateTime.Now.TimeOfDay.TotalSeconds, () => Job.IsBusy, () => Job.Current?.Progress.Fraction ?? 0);

        AddChild(_trainView = new TrainView(_train, _route, _carriages, _models, _registry));
        if (_trainView.HasKey)
        {
            // Parked. The driver starts with the key.
            _train.Controls.Key = DriverKey.Out;
            _train.Controls.ParkingBrake = true;
        }
        if (Graphics.Current.Particles != EffectQuality.Off) AddChild(_particles = new TrainParticles(_train, _route, _trainView.Places, Graphics.Current.Particles));
        AddChild(new ResolutionKeeper());
        AddChild(_cameras = new CameraRig(_trainView));
        // The map knows no joints in the rails. Where the blocks of the signals end there is an insulated one (estimate: at every main signal).
        if (SoundView.IsOn) AddChild(_sound = new SoundView(_train, _route, _carriages, _sounds, () => _signals.Signals.Where(s => s.IsMain).Select(s => s.RouteDistance).OfType<double>()));
        _program = DriveProgram.FromCommandLine(_registry, _train, _cameras);
        AddChild(_hud = new Hud(_registry, _train, _route, _signals, new Hud.Actions(
            Map: () => _map.Toggle(),
            Camera: () => _cameras.Toggle(),
            Pause: () => _pause.Visible = true,
            IsInCab: () => _cameras.InCab,
            IsPaused: () => _pause.Visible)));
        void HoldNextSignal()
        {
            if (_signals.NextMain(_train.Position) is not { } signal) return;
            var hold = _registry[$"world.signal.{signal.Data.Id}.hold"];
            hold.TryWrite(1 - hold.Value);
        }
        if (TouchMode.IsOn)
        {
            var desk = new DrivingDesk(_registry, protection, new DrivingDesk.Actions(
                Menu: () => _pause.Visible = true,
                Map: () => _map.Toggle(),
                Camera: () => _cameras.Toggle(),
                Values: () => _hud.ToggleValues(),
                Help: () => _hud.ToggleHelp(),
                HoldNextSignal: HoldNextSignal,
                IsInCab: () => _cameras.InCab));
            _hud.AddChild(desk);
            AddChild(new Fingers(desk.Take, _trainView.Take, _cameras.Take));
        }
        _hud.AddChild(_map = new MapView(_route, _train, _registry, _signals));
        _hud.AddChild(_pause = new PauseScreen(_graph.Data.Name, protection, new PauseScreen.Actions(
            Restart: _actions.Restart,
            ChangeTrain: _actions.ChangeTrain,
            Edit: () => _actions.Edit(_trainView.LeadBody.Transform.TranslatedLocal(new Vector3(14, 12, 30))),
            Leave: _actions.Leave)));
        AddChild(_controls = new Controls(_registry, _cameras, _hud, new ProtectionKeys(protection, _registry), new Controls.Actions(
            ChangeTrain: _actions.ChangeTrain,
            Restart: _actions.Restart,
            ToggleMap: () => _map.Toggle(),
            HoldNextSignal: HoldNextSignal,
            Escape: () =>
            {
                if (_map.Visible) _map.Toggle();
                else _pause.Visible = !_pause.Visible;
            })));

        var lan = args.Contains("--lan");
        try
        {
            _api = new ApiServer(_registry, int.TryParse(Main.Option("--port"), out var port) ? port : 8470, lan, PairingCode);
            var address = $"http://localhost:{_api.Port}";
            if (lan)
            {
                var ip = IP.GetLocalAddresses().FirstOrDefault(a =>
                    a.StartsWith("192.168.") || a.StartsWith("10.") || a.StartsWith("172."));
                address = $"http://{ip ?? "<this computer>"}:{_api.Port}/?code={_api.PairingCode}";
            }
            (_hud.Address, _pause.Address) = (address, address);
            GD.Print($"Remote cab: {address}");
        }
        catch (SocketException e)
        {
            GD.PushWarning($"The API could not start: {e.Message}");
        }

        if (Main.Option("--screenshots") is { } directory) _ = TakeScreenshots(directory);
        if (ViewTour.FromCommandLine(s => Draw.ToTransform(_route.PoseAt(_route.Origin + s)), _cameras) is { } tour)
        {
            _hud.Visible = false;
            AddChild(tour);
        }
    }

    private void AddStopBoard(RouteLine route)
    {
        var board = TrackMesh.StopBoard(this);
        void Place() => board.Transform = Draw.ToTransform(route.PoseAt(route.Destination + _train.Length / 2));
        Place();
        route.Changed += Place;
    }

    public override void _Process(double delta)
    {
        if (!_pause.Visible)
        {
            _controls.Update(delta);
            // A stalled frame must not make the train jump.
            var step = Math.Min(delta, 0.1);
            if (ViewTour.Ride.Speed is { } speed) _train.SetSpeed(speed);
            if (ViewTour.Ride.Lever is { } lever) (_train.Controls.Key, _train.Controls.ParkingBrake, _train.Controls.Reverser, _train.Controls.CombinedLever) = (DriverKey.On, false, 1, lever);
            if (ViewTour.Ride.Brake is { } brake) _train.Controls.BrakeLever = brake;
            _program?.Update(step);
            _train.Advance(step);
            _crossings.Update(_train.Position, _train.Length, _train.Speed, step);
        }

        UpdateSignals();
        _api?.Pump();
        _trainView.Update(delta);
        // A puff must not be over before a stalled frame has ended.
        _particles?.Update(Math.Min(delta, 0.1), _cameras.InCab);
        _origin.Follow(_trainView.LeadBody.Position);
        _cameras.Update(delta);
        _sound?.Update(delta, _trainView.LeadBody, _cameras.IsShown, _cameras.InCab, _pause.Visible);
        _hud.Update();
    }

    public override void _ExitTree()
    {
        _api?.Dispose();
        _origin.Reset();
    }

    private void UpdateSignals() => _signals.Update(_train.Position, _route.Destination + _train.Length / 2);

    /// <summary>For <see cref="TouchTest"/>.</summary>
    internal VariableRegistry Registry => _registry;
    internal bool HasProtection => _train.Protection is { Controls.Count: > 0 };
    internal Vector2? PlaceOf(string variable, bool press = false) => _trainView.PlaceOf(variable, press);
    internal bool IsInCab => _cameras.InCab;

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
        // Run on quickly to the middle of the line.
        var target = (_route.Origin + _route.Destination) / 2;
        _train.Controls.CombinedLever = 0;
        _train.SetSpeed(60);
        await Wait((target - _train.Position) / 60);
        await Save("4-cab-on-the-way");
        _cameras.Toggle();
        await Wait(0.3);
        await Save("5-chase-on-the-way");
        _map.Toggle();
        await Wait(0.3);
        await Save("6-map");
        GetTree().Quit();
    }
}
