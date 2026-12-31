using System;
using Godot;
using Weltgleis.Core.Braking;
using Weltgleis.Core.Network;
using Weltgleis.Core.Signalling;
using Weltgleis.Core.Simulation;
using Weltgleis.Core.Variables;
using Weltgleis.Game.Touch;

namespace Weltgleis.Game;

/// <summary>Plain text display of the most important values.</summary>
public partial class Hud(VariableRegistry registry, TrainSimulation train, RouteLine route,
    Interlocking signals) : CanvasLayer
{
    private const string Help = """
        Up / Down      combined lever (traction / electric brake), X = zero
        D / A          train brake more / less, S (hold) = fill, Space = emergency
        E / Q          direct brake more / less
        R / F          AFB target speed +/- 10 km/h (0 = off)
        K              key: insert, turn, take out (only in neutral)
        PageUp / Down  direction (only at standstill)
        P parking brake   G sand   L rail condition   N next signal stop / clear
        M map and destination
        C camera (right mouse button looks around, wheel zooms), in the cab the mouse works the levers
        V change the train (starts again)
        Backspace restart   H hide help   Esc pause and main menu
        """;

    private const string TouchHelp = """
        One finger looks around, two come closer or go further away.
        Camera changes between outside and the cab.

        In the cab the levers, buttons and screens work with the
        fingers, several at once. The desk with levers for the
        thumbs can be shown there as well.

        To drive off: turn the key on, choose Forward, release the
        parking brake and the train brake, and give some power.
        The AFB keeps a speed by itself. Signal clears the next
        signal or puts it back to stop.

        Map shows the line; a tap on a track makes it the destination.
        Menu stops the time. Another train and a new start are there.
        """;

    private readonly Label _values = new() { Position = new Vector2(16, 12) };
    private readonly Label _help = new() { Text = TouchMode.IsOn ? TouchHelp : Help };

    public string Address { get; set; } = "";

    public override void _Ready()
    {
        var font = new SystemFont { FontNames = ["monospace"] };
        foreach (var label in new[] { _values, _help })
        {
            label.AddThemeFontOverride("font", font);
            label.AddThemeFontSizeOverride("font_size", TouchMode.IsOn ? 14 : 17);
            label.AddThemeColorOverride("font_outline_color", Colors.Black);
            label.AddThemeConstantOverride("outline_size", 5);
            AddChild(label);
        }
        if (!TouchMode.IsOn)
        {
            _help.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomLeft, Control.LayoutPresetMode.Minsize, 16);
            return;
        }
        // In the middle, because the desk is below.
        _help.AddThemeFontSizeOverride("font_size", 17);
        _help.AddThemeStyleboxOverride("normal", new StyleBoxFlat { BgColor = new Color(0.05f, 0.06f, 0.08f, 0.9f), ContentMarginLeft = 20, ContentMarginRight = 20, ContentMarginTop = 16, ContentMarginBottom = 16 });
        _help.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.Center, Control.LayoutPresetMode.Minsize);
        _help.Visible = false;
        var margins = TouchMode.Margins(GetWindow());
        _values.Position += new Vector2(margins.Left, margins.Top);
    }

    public void ToggleHelp() => _help.Visible = !_help.Visible;

    public void ToggleValues() => _values.Visible = !_values.Visible;

    // Which key helps. A tablet has none.
    private static string Hint(string key) => TouchMode.IsOn ? "" : $" ({key})";

    private string LineText(Func<string, double> value)
    {
        var limit = value("track.speed_limit_kmh");
        var text = $"Speed limit {(limit > 0 ? $"{limit,6:0} km/h" : "  unknown")}";
        if (value("loco.speed_kmh") > limit + 3 && limit > 0) text += "   TOO FAST";
        if (route.NextSpeedDrop(train.Position) is var (distance, speed) && distance - train.Position < 1500)
            text += $"   then {speed * 3.6:0} in {distance - train.Position:0} m";
        text += $"\nSignal      {SignalText(value)}";
        var way = route.WayAt(train.Position).Way;
        var here = way.Tunnel ? "tunnel" : way.Bridge ? "bridge" : "open line";
        return $"{text}\nLine        {route.Graph.Data.Name}, {here}{(route.Graph.Data.HeightSpacing is { } m ? $"\nHeights     rough, from a model with {m:0} m spacing" : "")}\nMap data    {route.Graph.Data.Attribution.Replace(", heights:", ",\n            heights:").Replace(" and © Airbus", "\n            and © Airbus").Replace(" provided under", "\n            provided under").Replace(", https", ",\n            https")}";
    }

    private string SignalText(Func<string, double> value)
    {
        var passed = value("track.signal.passed_at_stop");
        var warning = passed > 0 ? $"   PASSED AT STOP: {passed:0}" : "";
        if (signals.NextMain(train.Position) is not { } next) return $"none ahead{warning}";
        var speed = next.SlowSpeedKmh > 0 ? $" ({next.SlowSpeedKmh:0} km/h)" : "";
        return $"{next.AspectName}{speed} in {value("track.signal.next.distance"):0} m{warning}";
    }

    /// <summary>Says why nothing happens when the driver asks for traction in vain.</summary>
    private string NoTraction() => train.Controls.CombinedLever <= 0 ? "" : train.TractionLock switch
    {
        TractionLock.NoCatenary => $"   NO TRACTION: no overhead line here{Hint("V = other train")}",
        TractionLock.NoKey => $"   NO TRACTION: the key is not turned{Hint("K")}",
        TractionLock.ParkingBrake => $"   NO TRACTION: parking brake{Hint("P")}",
        TractionLock.TrainBrake => $"   NO TRACTION: train brake applied{Hint("A")}",
        TractionLock.NeutralDirection => $"   NO TRACTION: direction neutral{Hint("PageUp")}",
        TractionLock.NoDrive => $"   NO TRACTION: no locomotive{Hint("V = other train")}",
        _ => "",
    };

    public void Update()
    {
        double V(string name) => registry[name].Value;
        var controls = train.Controls;
        var brake = controls.BrakeValve == BrakeValvePosition.Service
            ? $"service {controls.ServiceBrake:P0}" : controls.BrakeValve.ToString().ToLowerInvariant();
        var direction = controls.Key switch { DriverKey.Out => "key out", DriverKey.Inserted => "key not turned", _ => controls.Reverser switch { 1 => "forwards", -1 => "backwards", _ => "neutral" } };
        var afb = controls.AfbSpeed > 0 ? $"{V("cab.afb.speed_kmh"):0} km/h" : "off";

        _values.Text = $"""
            Train       {train.Leader.Definition.Name}{(train.Vehicles.Count > 1 ? $" + {train.Vehicles.Count - 1}" : "")}, {train.Mass / 1000:0} t, {train.Length:0} m
            Speed       {V("loco.speed_kmh"),6:0.0} km/h    AFB {afb}
            Lever       {controls.CombinedLever,6:+0.00;-0.00;0.00}         {direction}
            Traction    {V("train.traction_force") / 1000,6:0} kN      E-brake {V("train.dynamic_brake_force") / 1000:0} kN{NoTraction()}
            Train brake {brake}
            Pipe        {V("loco.brake.pipe_pressure"),6:0.00} bar     Cylinder {V("loco.brake.cylinder_pressure"):0.00} bar
            Gradient    {V("track.gradient_permille"),6:0;-0;0} ‰
            Next stop   {V("track.stop.distance"),6:0.0} m
            {LineText(V)}
            Rail        {train.RailCondition.ToString().ToLowerInvariant()}{(controls.ParkingBrake ? "   PARKING BRAKE" : "")}{(controls.Sander ? "   SAND" : "")}{(V("loco.wheel_slip") != 0 ? "   WHEEL SLIP" : "")}
            Remote cab  {Address}{(Job.IsBusy ? $"\nIn the background {Job.Current!.Progress.Fraction:P0}" : "")}
            """;
    }
}
