using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Weltgleis.Core.Braking;
using Weltgleis.Core.Physics;
using Weltgleis.Core.Network;
using Weltgleis.Core.Signalling;
using Weltgleis.Core.Simulation;
using Weltgleis.Core.Units;
using Weltgleis.Core.Variables;
using Weltgleis.Game.Style;
using Weltgleis.Game.Touch;

namespace Weltgleis.Game.Driving;

/// <summary>
/// What is shown over the world while driving, as little as possible: speed, limit and the next signal. Everything else
/// comes when it matters, or with the button "Values". It looks the same in both appearances.
/// </summary>
public partial class Hud(VariableRegistry registry, TrainSimulation train, RouteLine route,
    Interlocking signals, Hud.Actions actions) : CanvasLayer
{
    /// <summary>What the buttons at the top do, and what the display needs to know.</summary>
    public sealed record Actions(Action Map, Action Camera, Action Pause, Func<bool> IsInCab, Func<bool> IsPaused);

    private const float Edge = 20;
    private static readonly Color Faint = new(1, 1, 1, 0.3f);
    private const double ToolsStay = 3, HintStays = 10, RefusalStays = 4, Approaching = 1500; // s, s, s, m

    private readonly HBoxContainer _strip = new(), _tools = new(), _levers = new();
    private readonly PanelContainer _stripPlate = Plate(), _leverPlate = Plate(), _stopPlate = Plate(), _valuesPlate = Plate(), _help = new() { ThemeTypeVariation = DesignTheme.Card, Visible = false };
    private readonly Label _speed = Number(66), _unit = Small("km/h"), _nextDistance = Number(32), _signalDistance = Number(32);
    private readonly PanelContainer _speedBox = new();
    private readonly StyleBoxFlat _tooFast = new() { BgColor = Colors.Transparent, ContentMarginLeft = 10, ContentMarginRight = 10 };
    private readonly LimitSign _limit = new(62), _next = new(46);
    private readonly SignalLamp _lamp = new();
    private HBoxContainer _nextPair = null!, _signalPair = null!;
    private Label _signalUnit = null!;
    private readonly VBoxContainer _warnings = new();
    private readonly List<(PanelContainer Plate, StyleBoxFlat Style, Label Text)> _chips = [];
    private readonly LeverGauge _gauge = new();
    private readonly Label _leverValue = Small(), _pipe = Number(32), _cylinder = Number(32), _stopName = Text(20), _stopDistance = Number(28), _credit = Small(), _hint = Small();
    private ProtectionPlate? _protection;
    private readonly GridContainer _values = new() { Columns = 2 };
    private readonly Dictionary<string, Label> _rows = [];
    private Button _valuesButton = null!;
    private Vector2 _mouse;
    private double _toolsUntil, _refusedUntil, _age;
    private Variable? _refused;

    /// <summary>Where a second device finds the remote cab.</summary>
    public string Address { get; set; } = "";

    public override void _Ready()
    {
        // ---- Speed, limit and signal
        _strip.AddThemeConstantOverride("separation", 26);
        _speedBox.AddThemeStyleboxOverride("panel", _tooFast);
        var speed = new HBoxContainer();
        speed.AddThemeConstantOverride("separation", 8);
        Hold(_speed, "888");
        _unit.SizeFlagsVertical = Control.SizeFlags.ShrinkEnd;
        speed.AddChild(_speed);
        speed.AddChild(_unit);
        _speedBox.AddChild(speed);
        _strip.AddChild(_speedBox);
        _strip.AddChild(_limit);
        (_nextPair, _) = Pair(_next, _nextDistance);
        (_signalPair, _signalUnit) = Pair(_lamp, _signalDistance);
        _strip.AddChild(_nextPair);
        _strip.AddChild(_signalPair);
        _stripPlate.AddChild(_strip);

        // ---- Lever and brake, while they do something
        _levers.AddThemeConstantOverride("separation", 26);
        var lever = new VBoxContainer();
        var head = new HBoxContainer();
        head.AddChild(Small("Lever"));
        _leverValue.AddThemeFontOverride("font", Design.Figures);
        Hold(_leverValue, "AFB 888   +8.88");
        _leverValue.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        head.AddChild(_leverValue);
        lever.AddChild(head);
        lever.AddChild(_gauge);
        _levers.AddChild(lever);
        _levers.AddChild(Column("Pipe", _pipe, "bar"));
        _levers.AddChild(Column("Cylinder", _cylinder, "bar"));
        _leverPlate.AddChild(_levers);

        // ---- Where the train stops
        var stop = new HBoxContainer();
        stop.AddThemeConstantOverride("separation", 14);
        var flag = Text(20);
        (flag.Text, flag.VerticalAlignment) = (Glyph.Flag, VerticalAlignment.Center);
        flag.AddThemeFontOverride("font", Design.Icons);
        stop.AddChild(flag);
        _stopName.VerticalAlignment = VerticalAlignment.Center;
        Hold(_stopDistance, "-888 m");
        stop.AddChild(_stopName);
        stop.AddChild(_stopDistance);
        _stopPlate.AddChild(stop);

        // ---- All values
        _values.AddThemeConstantOverride("h_separation", 24);
        _values.AddThemeConstantOverride("v_separation", 0);
        foreach (var name in new[] { "Train", "Lever", "AFB", "Traction", "Brake", "Pipe", "Air", "Doors", "Gradient", "Next stop", "Speed limit", "Signal", "Line", "Rail", "Remote cab", "In the background" })
        {
            var (key, value) = (Small(name), Text(18));
            key.SizeFlagsVertical = Control.SizeFlags.ShrinkBegin;
            _values.AddChild(key);
            _values.AddChild(value);
            _rows[name] = value;
        }
        _valuesPlate.AddChild(_values);
        _valuesPlate.Visible = false;

        // ---- Buttons at the top. On a tablet the desk has them.
        _tools.AddThemeConstantOverride("separation", 8);
        _valuesButton = Tool(Glyph.List, ToggleValues);
        Tool(Glyph.Question, ToggleHelp);
        Tool(Glyph.Map, actions.Map);
        Tool(Glyph.Camera, actions.Camera);
        Tool(Glyph.Pause, actions.Pause);
        _tools.Visible = !TouchMode.IsOn;

        // ---- Small print
        _credit.Text = route.Graph.Data.Attribution.Replace('\n', ' ');
        _credit.AddThemeFontSizeOverride("font_size", 14);
        _hint.Text = "H  keys      Esc  pause";
        foreach (var label in new[] { _credit, _hint })
        {
            label.AddThemeColorOverride("font_outline_color", Colors.Black);
            label.AddThemeConstantOverride("outline_size", 4);
        }
        _help.AddChild(KeyList.Make(train.Protection));
        if (train.Protection is { Lamps.Count: > 0 } protection) AddChild(_protection = new ProtectionPlate(protection, registry) { MouseFilter = Control.MouseFilterEnum.Ignore });

        foreach (var control in new Control[] { _credit, _hint, _stripPlate, _warnings, _leverPlate, _stopPlate, _valuesPlate, _tools, _help })
        {
            control.MouseFilter = Control.MouseFilterEnum.Ignore;
            AddChild(control);
        }
        _help.MouseFilter = Control.MouseFilterEnum.Stop;
        registry.Refused += v => (_refused, _refusedUntil) = (v, _age + RefusalStays);
        _mouse = GetViewport().GetMousePosition();
    }

    public void ToggleHelp() => _help.Visible = !_help.Visible;

    public void ToggleValues() => _valuesPlate.Visible = !_valuesPlate.Visible;

    // ---- Pieces

    private static PanelContainer Plate() => new() { ThemeTypeVariation = DesignTheme.Hud };

    private static Label Text(int size)
    {
        var label = new Label();
        label.AddThemeColorOverride("font_color", Colors.White);
        label.AddThemeFontOverride("font", Design.SemiBold);
        label.AddThemeFontSizeOverride("font_size", size);
        return label;
    }

    private static Label Small(string text = "")
    {
        var label = Text(18);
        label.Text = text;
        label.AddThemeFontOverride("font", Design.Medium);
        label.AddThemeColorOverride("font_color", new Color(1, 1, 1, 0.85f));
        return label;
    }

    private static Label Number(int size)
    {
        var label = Text(size);
        label.AddThemeFontOverride("font", Design.Figures);
        label.VerticalAlignment = VerticalAlignment.Center;
        return label;
    }

    /// <summary>Gives a label the room for its longest text, so that what stands around it stays in its place.</summary>
    private static void Hold(Label label, string longest)
    {
        label.CustomMinimumSize = new Vector2(Mathf.Ceil(label.GetThemeFont("font").GetStringSize(longest, fontSize: label.GetThemeFontSize("font_size")).X), 0);
        label.HorizontalAlignment = HorizontalAlignment.Right;
    }

    /// <summary>A sign and how far away it is, always with the room for four digits.</summary>
    private static (HBoxContainer Pair, Label Unit) Pair(Control sign, Label number)
    {
        var pair = new HBoxContainer();
        pair.AddThemeConstantOverride("separation", 12);
        pair.AddChild(sign);
        var value = new HBoxContainer();
        value.AddThemeConstantOverride("separation", 6);
        Hold(number, "8888");
        value.AddChild(number);
        var unit = Small("m");
        unit.VerticalAlignment = VerticalAlignment.Center;
        Hold(unit, "km");
        unit.HorizontalAlignment = HorizontalAlignment.Left;
        value.AddChild(unit);
        pair.AddChild(value);
        return (pair, unit);
    }

    private static VBoxContainer Column(string name, Label number, string unit)
    {
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 0);
        column.AddChild(Small(name));
        var value = new HBoxContainer();
        value.AddThemeConstantOverride("separation", 6);
        Hold(number, "88.8");
        value.AddChild(number);
        var label = Small(unit);
        label.SizeFlagsVertical = Control.SizeFlags.ShrinkEnd;
        value.AddChild(label);
        column.AddChild(value);
        return column;
    }

    private Button Tool(string glyph, Action pressed)
    {
        var button = new IconButton(glyph, size: 24) { ThemeTypeVariation = DesignTheme.Tool, CustomMinimumSize = new Vector2(56, 56) };
        button.Pressed += pressed;
        _tools.AddChild(button);
        return button;
    }

    // ---- Every frame

    // Which key helps. A tablet has none.
    private static string Hint(string key) => TouchMode.IsOn ? "" : $" ({key})";

    /// <summary>Says why nothing happens when the driver asks for traction in vain.</summary>
    private string NoTraction() => train.Controls.CombinedLever <= 0 ? "" : train.TractionLock switch
    {
        TractionLock.NoCatenary => $"No traction: no overhead line here{Hint("V = other train")}",
        TractionLock.NoKey => $"No traction: the key is not turned{Hint("K")}",
        TractionLock.ParkingBrake => $"No traction: parking brake{Hint("P")}",
        TractionLock.TrainBrake => $"No traction: train brake applied{Hint("A")}",
        TractionLock.NeutralDirection => $"No traction: direction neutral{Hint("PageUp")}",
        TractionLock.MainSwitch => $"No traction: main switch off{Hint("B")}",
        TractionLock.Doors when train.Controls.ReleaseDoorsLeft => $"No traction: doors released{Hint("I = close")}",
        TractionLock.Doors when train.Controls.ReleaseDoorsRight => $"No traction: doors released{Hint("O = close")}",
        TractionLock.Doors => "No traction: doors not closed yet",
        TractionLock.NoDrive => $"No traction: no locomotive{Hint("V = other train")}",
        _ => "",
    };

    /// <summary>Says why a control did not move, for a few seconds or until it can.</summary>
    private string Refused() => _refused is not { } locked || _age > _refusedUntil ? "" : locked.Name switch
    {
        "cab.reverser" when train.Controls.Key != DriverKey.On => $"Direction: turn the key first{Hint("K")}",
        "cab.reverser" => $"Direction: only below {SpeedConversion.ToKilometresPerHour(DriverControls.LockSpeed):0} km/h{Hint("D = brake")}",
        "cab.key" when train.Controls.Reverser != 0 => $"Key: direction to neutral first{Hint(train.Controls.Reverser > 0 ? "PageDown" : "PageUp")}",
        "cab.key" => $"Key: only below {SpeedConversion.ToKilometresPerHour(DriverControls.LockSpeed):0} km/h{Hint("D = brake")}",
        "cab.main_switch" => "Main switch: this train has none",
        "cab.doors.release" or "cab.doors.release_left" or "cab.doors.release_right" => train.HasDoors ? $"Doors: only at a standstill{Hint("D = brake")}" : "Doors: this train has none",
        _ => "",
    };

    private string Doors()
    {
        var (left, right) = (train.Controls.ReleaseDoorsLeft, train.Controls.ReleaseDoorsRight);
        return !train.HasDoors ? "none" : left || right ? $"released {(left && right ? "on both sides" : left ? "left" : "right")}" : train.DoorsLocked ? "closed" : "closing";
    }

    public override void _Process(double delta)
    {
        _age += delta;
        var mouse = GetViewport().GetMousePosition();
        if (mouse.DistanceSquaredTo(_mouse) > 4) _toolsUntil = _age + ToolsStay;
        _mouse = mouse;
        // Only the way out stays when the mouse rests.
        var all = _age < _toolsUntil || _valuesPlate.Visible || _help.Visible;
        for (var i = 0; i < _tools.GetChildCount() - 1; i++) _tools.GetChild<Control>(i).Modulate = new Color(1, 1, 1, all ? 1 : 0);
    }

    public void Update()
    {
        // Behind the pause menu nothing is left standing.
        var paused = actions.IsPaused();
        foreach (var piece in GetChildren().OfType<Control>())
            if (piece is not (PauseScreen or MapView or DrivingDesk)) piece.Modulate = new Color(1, 1, 1, paused ? 0 : 1);
        if (paused) return;
        double V(string name) => registry[name].Value;
        var controls = train.Controls;
        var values = _valuesPlate.Visible;
        var cab = actions.IsInCab();

        // ---- Speed, limit and signal
        var (speed, limit) = (V("loco.speed_kmh"), V("track.speed_limit_kmh"));
        _speed.Text = $"{speed:0}";
        _tooFast.BgColor = limit > 0 && speed > limit + 3 ? Design.Red : Colors.Transparent;
        _limit.Value = limit > 0 ? $"{limit:0}" : "–";
        var drop = route.NextSpeedDrop(train.Position) is var (at, then) && at - train.Position < Approaching ? (Distance: at - train.Position, Speed: then * 3.6) : default((double Distance, double Speed)?);
        // What is not there is faint. If it went away, everything beside it would jump.
        _nextPair.Modulate = drop is null ? Faint : Colors.White;
        (_next.Value, _nextDistance.Text) = drop is { } d ? ($"{d.Speed:0}", $"{Math.Max(0, d.Distance):0}") : ("–", "–");
        var signal = signals.NextMain(train.Position);
        _signalPair.Modulate = signal is null ? Faint : Colors.White;
        _lamp.State = signal?.State;
        var toSignal = V("track.signal.next.distance");
        (_signalDistance.Text, _signalUnit.Text) = signal is null ? ("–", "m") : toSignal < 9999.5 ? ($"{toSignal:0}", "m") : ($"{toSignal / 1000:0.0}", "km");


        // ---- Warnings
        var chip = 0;
        void Warn(string text, Color colour)
        {
            if (chip == _chips.Count) AddChip();
            var (plate, style, label) = _chips[chip++];
            (plate.Visible, style.BgColor, label.Text) = (true, colour, text);
        }
        if (V("track.signal.passed_at_stop") is > 0 and var passed) Warn($"Signal passed at stop: {passed:0}", Design.Red);
        if (_refused?.CanWrite == true) _refused = null;
        if (Refused() is { Length: > 0 } locked) Warn(locked, Design.Amber);
        if (NoTraction() is { Length: > 0 } why) Warn(why, Design.Amber);
        if (V("loco.wheel_slip") != 0) Warn("Wheel slip", Design.Amber);
        if (controls.ParkingBrake) Warn("Parking brake", Design.Plate);
        if (controls.Sander) Warn("Sand", Design.Plate);
        if (!train.DoorsLocked) Warn($"Doors {Doors()}", Design.Plate);
        if (train.HasMainSwitch && !controls.MainSwitch) Warn("Main switch off", Design.Plate);
        if (V("train.main_reservoir_pressure") is < AirSupply.HornPressure + 1 and var air) Warn($"Little air: {air:0.0} bar", Design.Amber);
        if (controls.Wiper != WiperMode.Off) Warn($"Wipers: {controls.Wiper.ToString().ToLowerInvariant()}", Design.Plate);
        if (controls.Reverser < 0) Warn("Backwards", Design.Plate);
        if (train.RailCondition != RailCondition.Dry) Warn($"Rails {train.RailCondition.ToString().ToLowerInvariant()}", Design.Plate);
        for (var i = chip; i < _chips.Count; i++) _chips[i].Plate.Visible = false;

        _protection?.Update();

        // ---- Lever and brake
        var (pipe, cylinder) = (V("loco.brake.pipe_pressure"), V("loco.brake.cylinder_pressure"));
        var braking = pipe < 4.85 || cylinder > 0.05;
        var lever = controls.CombinedLever;
        // The levers of the cab and of the desk show it themselves.
        _leverPlate.Visible = values || !cab && !TouchMode.IsOn && (Math.Abs(lever) > 0.001 || braking || controls.AfbSpeed > 0);
        _gauge.Value = (float)lever;
        _leverValue.Text = controls.AfbSpeed > 0 ? $"AFB {V("cab.afb.speed_kmh"):0}   {lever:+0.00;-0.00;0.00}" : $"{lever:+0.00;-0.00;0.00}";
        (_pipe.Text, _cylinder.Text) = ($"{pipe:0.0}", $"{cylinder:0.0}");

        // ---- Where the train stops
        var toStop = V("track.stop.distance");
        _stopPlate.Visible = values || Math.Abs(toStop) < Approaching;
        _stopName.Text = route.StationNear(route.Destination);
        _stopDistance.Text = Math.Abs(toStop) < 1000 ? $"{toStop:0} m" : $"{toStop / 1000:0.0} km";

        if (values) UpdateValues(V, signal is null ? "none ahead" : $"{signal.AspectName}{(signal.SlowSpeedKmh > 0 ? $" ({signal.SlowSpeedKmh:0} km/h)" : "")} in {V("track.signal.next.distance"):0} m");
        _hint.Visible = !TouchMode.IsOn && !cab && _age < HintStays;
        Arrange(cab);
    }

    private void UpdateValues(Func<string, double> value, string signal)
    {
        var controls = train.Controls;
        var brake = controls.BrakeValve == BrakeValvePosition.Service ? $"service {controls.ServiceBrake:P0}" : controls.BrakeValve.ToString().ToLowerInvariant();
        var direction = controls.Key switch { DriverKey.Out => "key out", DriverKey.Inserted => "key not turned", _ => controls.Reverser switch { 1 => "forwards", -1 => "backwards", _ => "neutral" } };
        var way = route.WayAt(train.Position).Way;
        var here = way.Tunnel ? "tunnel" : way.Bridge ? "bridge" : "open line";
        _rows["Train"].Text = $"{train.Leader.Definition.Name}{(train.Vehicles.Count > 1 ? $" + {train.Vehicles.Count - 1}" : "")}, {train.Mass / 1000:0} t, {train.Length:0} m";
        _rows["Lever"].Text = $"{controls.CombinedLever:+0.00;-0.00;0.00}, {direction}";
        _rows["AFB"].Text = controls.AfbSpeed > 0 ? $"{value("cab.afb.speed_kmh"):0} km/h" : "off";
        _rows["Traction"].Text = $"{value("train.traction_force") / 1000:0} kN, E-brake {value("train.dynamic_brake_force") / 1000:0} kN";
        _rows["Brake"].Text = $"{brake}{(controls.ParkingBrake ? ", parking brake" : "")}{(controls.Sander ? ", sand" : "")}";
        _rows["Pipe"].Text = $"{value("loco.brake.pipe_pressure"):0.00} bar, cylinder {value("loco.brake.cylinder_pressure"):0.00} bar";
        _rows["Air"].Text = $"{value("train.main_reservoir_pressure"):0.0} bar, compressor {(value("train.compressor") > 0 ? "runs" : controls.Compressor ? "ready" : "off")}";
        _rows["Doors"].Text = Doors();
        _rows["Gradient"].Text = $"{value("track.gradient_permille"):0;-0;0} ‰";
        _rows["Next stop"].Text = $"{value("track.stop.distance"):0.0} m";
        var limit = value("track.speed_limit_kmh");
        _rows["Speed limit"].Text = limit > 0 ? $"{limit:0} km/h" : "unknown";
        _rows["Signal"].Text = signal;
        _rows["Line"].Text = $"{route.Graph.Data.Name}, {here}{(route.Graph.Data.HeightSpacing is { } m ? $"\nheights rough, from a model with {m:0} m spacing" : "")}";
        _rows["Rail"].Text = train.RailCondition.ToString().ToLowerInvariant();
        _rows["Remote cab"].Text = Address;
        _rows["In the background"].Text = Job.IsBusy ? $"{Job.Current!.Progress.Fraction:P0}" : "nothing";
        // It only grows, so that it does not tremble with every number.
        _valuesPlate.CustomMinimumSize = new Vector2(Math.Max(_valuesPlate.CustomMinimumSize.X, _valuesPlate.GetCombinedMinimumSize().X), 0);
    }

    private void AddChip()
    {
        var style = new StyleBoxFlat { ContentMarginLeft = 16, ContentMarginRight = 16, ContentMarginTop = 6, ContentMarginBottom = 6 };
        var (plate, label) = (new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore }, Text(20));
        plate.AddThemeStyleboxOverride("panel", style);
        // Each as wide as its own words, so that none changes when another one comes or goes.
        plate.AddChild(label);
        _warnings.AddChild(plate);
        _chips.Add((plate, style, label));
    }

    /// <summary>Outside, the display stands at the bottom; in the cab and on a tablet at the top, where no levers are.</summary>
    private void Arrange(bool cab)
    {
        var safe = TouchMode.Margins(GetWindow());
        var size = GetViewport().GetVisibleRect().Size;
        var (left, top) = (safe.Left + Edge, safe.Top + Edge);
        var (right, bottom) = (size.X - safe.Right - Edge, size.Y - safe.Bottom - Edge);
        foreach (var control in new Control[] { _credit, _hint, _stripPlate, _warnings, _leverPlate, _stopPlate, _valuesPlate, _tools, _help }) control.ResetSize();
        _protection?.ResetSize();

        _tools.Position = new Vector2(right - _tools.Size.X, top);
        var below = top; // the next free place at the top left
        var credit = new Vector2(right - _credit.Size.X, bottom - _credit.Size.Y + 12);
        _warnings.Alignment = BoxContainer.AlignmentMode.Begin;
        foreach (var (plate, _, _) in _chips) plate.SizeFlagsHorizontal = cab && !TouchMode.IsOn ? Control.SizeFlags.ShrinkEnd : Control.SizeFlags.ShrinkBegin;
        if (TouchMode.IsOn)
        {
            _stripPlate.Position = new Vector2(left, top);
            below = _stripPlate.Position.Y + _stripPlate.Size.Y + 8;
            // Between the buttons and the levers of the desk.
            credit.X = (size.X - _credit.Size.X) / 2;
        }
        else if (cab)
        {
            _stripPlate.Position = new Vector2(right - _stripPlate.Size.X, top + 56 + Edge);
            credit.X = left;
        }
        else _stripPlate.Position = new Vector2(left, bottom - _stripPlate.Size.Y);
        _credit.Position = credit;

        // Next to the speed, and the warnings on its other side.
        var (strip, protection) = (_stripPlate.GetRect(), _protection?.Size ?? Vector2.Zero);
        if (_protection is not null)
        {
            _protection.Position = TouchMode.IsOn ? new Vector2(left, below) : cab ? new Vector2(right - protection.X, strip.End.Y + 8) : new Vector2(left, strip.Position.Y - protection.Y - 8);
            if (TouchMode.IsOn) below += protection.Y + 8;
            strip = strip.Merge(_protection.GetRect());
        }

        if (_stopPlate.Visible)
        {
            _stopPlate.Position = new Vector2(left, below);
            below += _stopPlate.Size.Y + 8;
        }
        if (_valuesPlate.Visible) _valuesPlate.Position = new Vector2(left, below);

        var warnings = cab && !TouchMode.IsOn
            ? new Vector2(right - _warnings.Size.X, strip.End.Y + 8)
            : TouchMode.IsOn ? new Vector2(Math.Max(left, strip.End.X + 8), top)
            : new Vector2(left, strip.Position.Y - _warnings.Size.Y - 8);
        _warnings.Position = warnings;
        _leverPlate.Position = new Vector2(right - _leverPlate.Size.X, TouchMode.IsOn ? top + 72 + Edge : credit.Y - _leverPlate.Size.Y - 6);
        _hint.Position = new Vector2((size.X - _hint.Size.X) / 2, top);
        _help.Position = ((size - _help.Size) / 2).Round();
    }
}
