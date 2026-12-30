using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Sockets;
using System.Threading.Tasks;
using Godot;
using Weltgleis.Api;
using Weltgleis.Core.Network;
using Weltgleis.Core.Signalling;
using Weltgleis.Core.Terrain;
using Weltgleis.Core.Simulation;
using Weltgleis.Core.Track;
using Weltgleis.Core.Variables;

namespace Weltgleis.Game;

/// <summary>
/// One drive: puts the train on the line, runs the simulation and connects input, cameras, displays and the API to
/// it. The picture of the line itself is made before, see <see cref="NetworkView"/>.
/// </summary>
public partial class Drive : Node3D
{
    /// <summary>Starting again from the beginning, with the same or another train, and going back to the menu.</summary>
    /// <param name="Edit">Opens the editor at a place, or null where nothing can be edited.</param>
    public sealed record Actions(Action<TrainChoice> Restart, Action Leave, Action<Transform3D>? Edit);

    // Stays the same for every drive, so a paired device can reconnect.
    private static readonly string PairingCode = ApiServer.NewPairingCode();

    private readonly TrackGraph? _graph;
    private readonly IReadOnlyList<PlatformPiece> _platforms;
    private readonly TrainChoice _choice;
    private readonly Actions _actions;
    private readonly VariableRegistry _registry = new();
    private TrackLayout? _testTrack;
    private RouteLine? _route;
    private Interlocking? _signals;
    private LevelCrossings? _crossings;
    private MapView? _map;
    private Control _pause = null!;
    private TrainSimulation _train = null!;
    private TrainView _trainView = null!;
    private CameraRig _cameras = null!;
    private Hud _hud = null!;
    private Controls _controls = null!;
    private ApiServer? _api;

    /// <param name="graph">The network to drive on, or null for the test track.</param>
    internal Drive(TrackGraph? graph, IReadOnlyList<PlatformPiece> platforms, TrainChoice choice, Actions actions) =>
        (_graph, _platforms, _choice, _actions) = (graph, platforms, choice, actions);

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        ILine line = _graph is null ? _testTrack = TrackLayout.TestTrack() : _route = RouteLine.Between(_graph);

        var diesel = _choice.Diesel ?? _route?.HasCatenary() == false;
        var consist = new[] { Library.Vehicle(diesel ? "test-diesel" : "test-locomotive") }
            .Concat(Enumerable.Repeat(Library.Vehicle("test-coach"), _choice.Coaches)).ToArray();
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
            var rules = Library.LoadSignalRules();
            _signals = new Interlocking(_route!, rules);
            SignalVariables.Register(_registry, _signals, _train);
            UpdateSignals();
            AddChild(new SignalView(_signals, rules, _graph!, _platforms, Library.LoadStationStyles()));
            AddStopBoard(_route!);
            _crossings = new LevelCrossings(_route!);
            CrossingVariables.Register(_registry, _crossings, _train);
            AddChild(new CrossingView(_crossings, _graph!));
        }
        RegisterDownload();

        AddChild(_trainView = new TrainView(_train, line));
        AddChild(_cameras = new CameraRig(_trainView));
        AddChild(_hud = new Hud(_registry, _train, _route, _signals));
        if (_route is not null) _hud.AddChild(_map = new MapView(_route, _train, _registry, _signals!));
        _hud.AddChild(_pause = PauseMenu());
        AddChild(_controls = new Controls(_registry, _cameras, _hud, new Controls.Actions(
            SetCoaches: count => _actions.Restart(_choice with { Coaches = count }),
            ChangeLocomotive: () => _actions.Restart(_choice with { Diesel = !diesel }),
            Restart: () => _actions.Restart(_choice),
            ToggleMap: () => _map?.Toggle(),
            HoldNextSignal: () =>
            {
                if (_signals?.NextMain(_train.Position) is not { } signal) return;
                var hold = _registry[$"world.signal.{signal.Data.Id}.hold"];
                hold.TryWrite(1 - hold.Value);
            },
            Escape: () =>
            {
                if (_map is { Visible: true }) _map.Toggle();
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
            _hud.Address = address;
            GD.Print($"Remote cab: {address}");
        }
        catch (SocketException e)
        {
            GD.PushWarning($"The API could not start: {e.Message}");
        }

        if (Main.Option("--screenshots") is { } directory) _ = TakeScreenshots(directory);
    }

    /// <summary>Escape stops the time and offers what to do next.</summary>
    private Control PauseMenu()
    {
        var shade = new ColorRect { Color = new Color(0, 0, 0, 0.6f), Visible = false };
        shade.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var centre = new CenterContainer();
        shade.AddChild(centre);
        centre.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var column = new VBoxContainer { CustomMinimumSize = new Vector2(260, 0) };
        centre.AddChild(column);
        foreach (var (text, action) in new (string, Action?)[]
                 {
                     ("Continue", () => shade.Visible = false),
                     ("Start again", () => _actions.Restart(_choice)),
                     ("Edit the surroundings", _actions.Edit is null ? null : () => _actions.Edit(_trainView.LeadBody.GlobalTransform.TranslatedLocal(new Vector3(14, 12, 30)))),
                     ("Main menu", _actions.Leave),
                     ("Quit", () => GetTree().Quit()),
                 })
        {
            if (action is null) continue;
            var button = new Button { Text = text, FocusMode = Control.FocusModeEnum.None };
            button.Pressed += action;
            column.AddChild(button);
        }
        return shade;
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
            _train.Advance(step);
            _crossings?.Update(_train.Position, _train.Length, _train.Speed, step);
        }

        UpdateSignals();
        _api?.Pump();
        _trainView.Update(delta);
        _cameras.Update(delta);
        _hud.Update();
    }

    public override void _ExitTree() => _api?.Dispose();

    private void UpdateSignals() => _signals?.Update(_train.Position, _route!.Destination + _train.Length / 2);

    private void RegisterDownload()
    {
        _registry.Add(new Variable("world.download.active", VariableKind.Switch, "", () => Job.IsBusy ? 1 : 0));
        _registry.Add(new Variable("world.download.progress", VariableKind.Number, "", () => Job.Current?.Progress.Fraction ?? 0));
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
