using System;
using Godot;
using Weltgleis.Core.Braking;
using Weltgleis.Core.Variables;
using Weltgleis.Game.Driving;

namespace Weltgleis.Game;

/// <summary>Keyboard and gamepad. Like every input, it operates the train only through the registry.</summary>
internal partial class Controls(VariableRegistry registry, CameraRig cameras, Hud hud, ProtectionKeys protection, Controls.Actions actions) : Node
{
    /// <summary>Things outside the train that keys can do.</summary>
    public sealed record Actions(Action ChangeTrain, Action Restart, Action ToggleMap, Action ToggleTimetable,
        Action HoldNextSignal, Action Escape);

    private const double LeverRate = 0.6; // of full travel per second
    private const double BrakeStep = 0.15;
    private const float DeadZone = 0.2f;
    private bool _low, _high, _open; // what a key holds

    private double Get(string name) => registry[name].Value;
    private void Set(string name, double value) => registry[name].TryWrite(value);
    private void Add(string name, double change) => Set(name, Get(name) + change);
    private void Toggle(string name) => Set(name, Get(name) == 0 ? 1 : 0);
    private void Valve(BrakeValvePosition position) => Set("cab.brake_valve.position", (int)position);

    /// <summary>Levers that move while a key or stick is held.</summary>
    public void Update(double delta)
    {
        var lever = (Input.IsKeyPressed(Key.Up) ? 1.0 : 0) - (Input.IsKeyPressed(Key.Down) ? 1 : 0);
        var stick = -Input.GetJoyAxis(0, JoyAxis.LeftY);
        if (Math.Abs(stick) > DeadZone) lever += stick;
        if (lever != 0)
        {
            var before = Get("cab.combined_lever");
            var after = before + lever * LeverRate * delta;
            // Coming back to zero, rounding leftovers must not remain. Leaving zero, small steps must count.
            Set("cab.combined_lever", Math.Abs(after) < Math.Abs(before) && Math.Abs(after) < 0.005 ? 0 : after);
        }
        var direct = (Input.IsKeyPressed(Key.E) ? 1 : 0) - (Input.IsKeyPressed(Key.Q) ? 1 : 0);
        if (direct != 0) Add("cab.direct_brake", direct * LeverRate * delta);
        protection.Update();

        var shift = Input.IsKeyPressed(Key.Shift);
        Hold("cab.horn.low", Input.IsKeyPressed(Key.T) && !shift || Input.IsJoyButtonPressed(0, JoyButton.X), ref _low);
        Hold("cab.horn.high", Input.IsKeyPressed(Key.T) && shift, ref _high);
        Hold("cab.doors.open", Input.IsKeyPressed(Key.U), ref _open);
    }

    /// <summary>Writes only what changes, because a finger or the mouse may hold it as well.</summary>
    private void Hold(string name, bool held, ref bool before)
    {
        if (held != before) Set(name, held ? 1 : 0);
        before = held;
    }

    private void TrainBrake(double change)
    {
        var service = Get("cab.brake_valve.position") == (int)BrakeValvePosition.Service;
        var next = service ? Get("cab.brake_valve.service") + change : change > 0 ? 0.01 : 0;
        Set("cab.brake_valve.service", next);
        Valve(Get("cab.brake_valve.service") > 0 ? BrakeValvePosition.Service : BrakeValvePosition.Running);
    }

    public override void _UnhandledInput(InputEvent input)
    {
        protection.Press(input);
        switch (input)
        {
            case InputEventKey { Keycode: Key.S, Echo: false } fill:
                if (fill.Pressed) Valve(BrakeValvePosition.Release);
                else if (Get("cab.brake_valve.position") == (int)BrakeValvePosition.Release) Valve(BrakeValvePosition.Running);
                break;
            case InputEventKey { Pressed: true, Echo: false } key:
                switch (key.Keycode)
                {
                    case Key.X: Set("cab.combined_lever", 0); break;
                    case Key.D: TrainBrake(BrakeStep); break;
                    case Key.A: TrainBrake(-BrakeStep); break;
                    case Key.Space: Valve(BrakeValvePosition.Emergency); break;
                    case Key.R: Add("cab.afb.speed_kmh", 10); break;
                    case Key.F: Add("cab.afb.speed_kmh", -10); break;
                    case Key.Pageup: Add("cab.reverser", 1); break;
                    case Key.Pagedown: Add("cab.reverser", -1); break;
                    case Key.K: Set("cab.key", (Get("cab.key") + 1) % 3); break;
                    case Key.P: Toggle("cab.parking_brake"); break;
                    case Key.G: Toggle("cab.sander"); break;
                    case Key.B: Toggle("cab.main_switch"); break;
                    case Key.J: Toggle("cab.compressor"); break;
                    case Key.I: Toggle("cab.doors.release_left"); break;
                    case Key.O: Toggle("cab.doors.release_right"); break;
                    case Key.W: Set("cab.wiper", (Get("cab.wiper") + 1) % 4); break;
                    case Key.L: Set("world.rail_condition", (Get("world.rail_condition") + 1) % 3); break;
                    case Key.C: cameras.Toggle(); break;
                    case Key.M: actions.ToggleMap(); break;
                    case Key.Tab: actions.ToggleTimetable(); break;
                    case Key.N: actions.HoldNextSignal(); break;
                    case Key.V: actions.ChangeTrain(); break;
                    case Key.H: hud.ToggleHelp(); break;
                    case Key.Backspace: actions.Restart(); break;
                    case Key.Escape: actions.Escape(); break;
                }
                break;
            case InputEventJoypadButton { Pressed: true } button:
                switch (button.ButtonIndex)
                {
                    case JoyButton.RightShoulder: TrainBrake(BrakeStep); break;
                    case JoyButton.LeftShoulder: TrainBrake(-BrakeStep); break;
                    case JoyButton.B: Valve(BrakeValvePosition.Emergency); break;
                    case JoyButton.A: Set("cab.combined_lever", 0); break;
                    case JoyButton.Y: cameras.Toggle(); break;
                    case JoyButton.DpadUp: Add("cab.afb.speed_kmh", 10); break;
                    case JoyButton.DpadDown: Add("cab.afb.speed_kmh", -10); break;
                    case JoyButton.DpadRight: Add("cab.reverser", 1); break;
                    case JoyButton.DpadLeft: Add("cab.reverser", -1); break;
                    case JoyButton.Back: actions.Restart(); break;
                }
                break;
        }
    }
}
