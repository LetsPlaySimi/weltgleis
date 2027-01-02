using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Weltgleis.Core.Simulation;
using Weltgleis.Core.Variables;

namespace Weltgleis.Game;

/// <summary>
/// Drives by itself, for films and for checking sounds: --program "SECONDS:VARIABLE=VALUE;..." sets variables of the simulation, such as
/// "1:cab.combined_lever=1;20:cab.afb.speed_kmh=40". Instead of a variable, "view=cab[,YAW,PITCH,ANGLE]" and "view=chase[,YAW,PITCH,DISTANCE]" move
/// the camera, "down=1" and "up=1" hold a key of the keyboard, "picture=FILE.png" saves what is on the screen, "print=VARIABLE" writes what it is,
/// "click=VARIABLE" clicks on its control in the cab, or "click=Timetable" on the tablet, and "quit" ends the game. It starts ready to go and says every second how fast the train is.
/// </summary>
internal sealed class DriveProgram
{
    private readonly Queue<(double At, string Name, string Value)> _steps;
    private readonly VariableRegistry _registry;
    private readonly TrainSimulation _train;
    private readonly CameraRig _cameras;
    private readonly Func<string, Vector2?> _place;
    private double _time;

    private DriveProgram(string text, VariableRegistry registry, TrainSimulation train, CameraRig cameras, Func<string, Vector2?> place)
    {
        (_registry, _train, _cameras, _place) = (registry, train, cameras, place);
        (train.Controls.Key, train.Controls.ParkingBrake, train.Controls.Reverser) = (DriverKey.On, false, 1);
        _steps = new(text.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(part =>
        {
            var at = part.IndexOf(':');
            var (what, value) = part[(at + 1)..].Split('=') is [var n, var v] ? (n, v) : (part[(at + 1)..], "");
            return (double.Parse(part[..at], CultureInfo.InvariantCulture), what.Trim(), value);
        }).OrderBy(s => s.Item1));
    }

    public static DriveProgram? FromCommandLine(VariableRegistry registry, TrainSimulation train, CameraRig cameras, Func<string, Vector2?> place) =>
        Main.Option("--program") is { } text ? new(text, registry, train, cameras, place) : null;

    private async Task Save(string file)
    {
        await _cameras.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        _cameras.GetViewport().GetTexture().GetImage().SavePng(file);
    }

    public void Update(double delta)
    {
        if (Math.Floor(_time) != Math.Floor(_time + delta))
            GD.Print(string.Create(CultureInfo.InvariantCulture, $"Program {Math.Floor(_time + delta):0} s: {Math.Abs(_train.Speed) * 3.6:0.00} km/h at {_train.Position:0.0} m, {Engine.GetFramesPerSecond():0} fps"));
        _time += delta;
        while (_steps.TryPeek(out var step) && step.At <= _time)
        {
            _steps.Dequeue();
            float[] Numbers() => [.. step.Value.Split(',').Skip(1).Select(n => float.Parse(n, CultureInfo.InvariantCulture))];
            if (step.Name == "quit") _cameras.GetTree().Quit();
            else if (step.Name == "print") GD.Print(_registry.TryGet(step.Value, out var shown) ? $"{step.Value}: {shown!.Text ?? shown.Value.ToString("0.##", CultureInfo.InvariantCulture)}" : $"There is no {step.Value}.");
            else if (step.Name == "picture") _ = Save(step.Value);
            else if (step.Name == "click")
            {
                if (_place(step.Value) is not { } at) GD.PushWarning($"There is no {step.Value} to click on in the cab.");
                else foreach (var pressed in new[] { true, false }) _cameras.GetViewport().PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = pressed, Position = at, GlobalPosition = at }, inLocalCoords: true);
            }
            else if (step.Name is "down" or "up")
            {
                var key = OS.FindKeycodeFromString(step.Value);
                Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = step.Name == "down" });
            }
            else if (step.Name == "view") _cameras.Look(step.Value.StartsWith("cab", StringComparison.Ordinal), Numbers().ElementAtOrDefault(0), Numbers().ElementAtOrDefault(1), Numbers() is [_, _, var reach, ..] ? reach : null);
            else if (!_registry.TryGet(step.Name, out var variable) || !variable!.TryWrite(double.Parse(step.Value, CultureInfo.InvariantCulture))) GD.PushWarning($"The program cannot set {step.Name}.");
        }
    }
}
