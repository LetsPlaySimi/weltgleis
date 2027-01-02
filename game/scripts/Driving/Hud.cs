using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Weltgleis.Core.Braking;
using Weltgleis.Core.Interface;
using Weltgleis.Core.Physics;
using Weltgleis.Core.Network;
using Weltgleis.Core.Signalling;
using Weltgleis.Core.Simulation;
using Weltgleis.Core.Timetables;
using Weltgleis.Core.Units;
using Weltgleis.Core.Variables;
using Weltgleis.Game.Style;
using Weltgleis.Game.Touch;

namespace Weltgleis.Game.Driving;

/// <summary>
/// What is shown over the world while driving, as little as possible: the speed and the track ahead. Everything else comes when it
/// matters, or with the button "Values". It looks the same in both appearances.
/// </summary>
public partial class Hud(VariableRegistry registry, TrainSimulation train, RouteLine route,
    Interlocking signals, Journey? journey, Hud.Actions actions) : CanvasLayer
{
    /// <summary>What the buttons at the top do, and what the display needs to know.</summary>
    public sealed record Actions(Action Map, Action Camera, Action Pause, Func<bool> IsInCab, Func<bool> IsPaused);

    private const float Edge = 20;
    private const double ToolsStay = 3, HintStays = 10, RefusalStays = 4, Approaching = 1500; // s, s, s, m

    private readonly HBoxContainer _tools = new();
    private readonly PanelContainer _valuesPlate = new() { ThemeTypeVariation = DesignTheme.Hud }, _help = new() { ThemeTypeVariation = DesignTheme.Card, Visible = false };
    private readonly SpeedDial _dial = new(SpeedConversion.ToKilometresPerHour(train.MaxSpeed));
    private readonly TrackPlate _track = new(train.Protection, registry);
    private readonly VBoxContainer _warnings = new();
    private readonly List<(PanelContainer Plate, StyleBoxFlat Style, Label Text)> _chips = [];
    private readonly Label _credit = Small(), _hint = Small();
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

        foreach (var control in new Control[] { _credit, _hint, _dial, _track, _warnings, _valuesPlate, _tools, _help })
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

    /// <summary>What the timetable asks for at a stop. On the way it is beside the line of the track ahead.</summary>
    private string Task() => journey?.Here is not { } here ? "" : journey.Task switch
    {
        JourneyTask.OpenDoors => here.Plan.Sides switch
        {
            PlatformSides.Left => $"Open the doors on the left{Hint("I")}",
            PlatformSides.Right => $"Open the doors on the right{Hint("O")}",
            _ => $"Open the doors{Hint("I or O")}",
        },
        JourneyTask.Board => "Passengers get on and off",
        JourneyTask.Wait or JourneyTask.Depart when here.Plan.Departure is not null => $"Departure {TimetableScreen.Clock(here.Plan.Departure)}",
        _ => "",
    };

    /// <summary>The clock, and when the train should be at the next stop.</summary>
    private TrackPlate.Times? Times() => journey is null ? null
        : new(TimetableScreen.Clock(journey.Now), TimetableScreen.Clock((journey.Next ?? journey.Here)?.Plan.Arrival), Journey.Minutes(journey.Delay));

    /// <summary>What the levers do, in a word or two.</summary>
    private string Levers(Func<string, double> value)
    {
        var (lever, cylinder) = (train.Controls.CombinedLever, value("loco.brake.cylinder_pressure"));
        return cylinder > 0.05 ? $"Brake {cylinder:0.0} bar"
            : lever < -0.001 || value("loco.brake.pipe_pressure") < 4.85 ? "Brake"
            : train.Controls.AfbSpeed > 0 ? $"AFB {value("cab.afb.speed_kmh"):0}"
            : lever > 0.001 ? "Power" : "";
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
            if (piece is not (PauseScreen or TimetableScreen or MapView or DrivingDesk)) piece.Modulate = new Color(1, 1, 1, paused ? 0 : 1);
        if (paused) return;
        double V(string name) => registry[name].Value;
        var controls = train.Controls;
        var values = _valuesPlate.Visible;
        var cab = actions.IsInCab();

        // ---- Speed, and what comes
        var limit = V("track.speed_limit_kmh");
        var drop = route.NextSpeedDrop(train.Position) is var (at, then) ? (Speed: then * 3.6, Distance: Math.Max(0, at - train.Position)) : default((double Speed, double Distance)?);
        var signal = signals.NextMain(train.Position);
        _dial.Show(new SpeedDial.Reading(V("loco.speed_kmh"), limit, drop is { Distance: < Approaching } near ? near.Speed : null, controls.CombinedLever, Levers(V)));
        _track.Show(new TrackPlate.Ahead(
            drop is { Distance: < DisplayLayout.Reach } ? drop : null,
            signal is null ? default((Indication?, double)?) : (signal.State, V("track.signal.next.distance")),
            registry["track.stop.name"].Text ?? "", V("track.stop.distance"), Times()));

        // ---- Warnings
        var chip = 0;
        void Warn(string text, Color colour)
        {
            if (chip == _chips.Count) AddChip();
            var (plate, style, label) = _chips[chip++];
            (plate.Visible, label.Text) = (true, text);
            if (style.BgColor == colour) return;
            style.BgColor = colour;
            label.AddThemeColorOverride("font_color", colour == HudPaint.Amber ? Colors.Black : Colors.White);
        }
        if (V("track.signal.passed_at_stop") is > 0 and var passed) Warn($"Signal passed at stop: {passed:0}", HudPaint.Red);
        if (Task() is { Length: > 0 } task) Warn(task, journey!.Task == JourneyTask.Depart ? HudPaint.Amber : HudPaint.Back);
        if (_refused?.CanWrite == true) _refused = null;
        if (Refused() is { Length: > 0 } locked) Warn(locked, HudPaint.Amber);
        if (NoTraction() is { Length: > 0 } why) Warn(why, HudPaint.Amber);
        if (V("loco.wheel_slip") != 0) Warn("Wheel slip", HudPaint.Amber);
        if (controls.ParkingBrake) Warn("Parking brake", HudPaint.Back);
        if (controls.Sander) Warn("Sand", HudPaint.Back);
        if (!train.DoorsLocked) Warn($"Doors {Doors()}", HudPaint.Back);
        if (train.HasMainSwitch && !controls.MainSwitch) Warn("Main switch off", HudPaint.Back);
        if (V("train.main_reservoir_pressure") is < AirSupply.HornPressure + 1 and var air) Warn($"Little air: {air:0.0} bar", HudPaint.Amber);
        if (controls.Wiper != WiperMode.Off) Warn($"Wipers: {controls.Wiper.ToString().ToLowerInvariant()}", HudPaint.Back);
        if (controls.Reverser < 0) Warn("Backwards", HudPaint.Back);
        if (train.RailCondition != RailCondition.Dry) Warn($"Rails {train.RailCondition.ToString().ToLowerInvariant()}", HudPaint.Back);
        for (var i = chip; i < _chips.Count; i++) _chips[i].Plate.Visible = false;

        if (values) UpdateValues(V, signal is null ? "none ahead" : $"{signal.AspectName}{(signal.SlowSpeedKmh > 0 ? $" ({signal.SlowSpeedKmh:0} km/h)" : "")} in {V("track.signal.next.distance"):0} m");
        _hint.Visible = !TouchMode.IsOn && !cab && _age < HintStays;
        Arrange();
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
        var (plate, label) = (new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore }, Text(21));
        label.AddThemeFontOverride("font", HudPaint.Plain);
        plate.AddThemeStyleboxOverride("panel", style);
        // Each as wide as its own words, so that none changes when another one comes or goes.
        plate.AddChild(label);
        _warnings.AddChild(plate);
        _chips.Add((plate, style, label));
    }

    /// <summary>The display stands at the bottom; on a tablet at the top, because there the buttons are at the bottom.</summary>
    private void Arrange()
    {
        var safe = TouchMode.Margins(GetWindow());
        var size = GetViewport().GetVisibleRect().Size;
        var (left, top) = (safe.Left + Edge, safe.Top + Edge);
        var (right, bottom) = (size.X - safe.Right - Edge, size.Y - safe.Bottom - Edge);
        foreach (var control in new Control[] { _credit, _hint, _warnings, _valuesPlate, _tools, _help }) control.ResetSize();

        _tools.Position = new Vector2(right - _tools.Size.X, top);
        _dial.Position = new Vector2(left, TouchMode.IsOn ? top : bottom - _dial.Size.Y);
        _track.Position = _dial.Position + _track.Beside;
        foreach (var (plate, _, _) in _chips) plate.SizeFlagsHorizontal = TouchMode.IsOn ? Control.SizeFlags.ShrinkEnd : Control.SizeFlags.ShrinkBegin;
        if (TouchMode.IsOn)
        {
            // Between the buttons and the levers of the desk, and the warnings below the row at the top.
            _credit.Position = new Vector2((size.X - _credit.Size.X) / 2, bottom - _credit.Size.Y + 12);
            _warnings.Position = new Vector2(right - _warnings.Size.X, top + 72 + 8);
            _valuesPlate.Position = new Vector2(left + 540, _track.Position.Y + _track.Size.Y + 8);
        }
        else
        {
            _credit.Position = new Vector2(right - _credit.Size.X, bottom - _credit.Size.Y + 12);
            _warnings.Position = new Vector2(left, _dial.Position.Y - _warnings.Size.Y - 16);
            _valuesPlate.Position = new Vector2(left, top);
        }
        _hint.Position = new Vector2((size.X - _hint.Size.X) / 2, top);
        _help.Position = ((size - _help.Size) / 2).Round();
    }
}
