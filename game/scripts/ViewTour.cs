using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace Weltgleis.Game;

/// <summary>
/// Looks at a list of places one after the other, measures how fast they are drawn, and quits. It is for comparing the
/// same view before and after a change: --views "NAME:PLACE,RIGHT,UP,YAW,PITCH[,FOV[,SPEED]];..." with the metres along the line,
/// to the right of the track and above the rails, the angles in degrees to the left and up, and the speed in m/s for a ride along the line.
/// "NAME:cab[,YAW,PITCH,FOV]" and "NAME:chase[,YAW,PITCH,DISTANCE]" look from the train instead, which starts at --at METRES along the line
/// and keeps --speed M/S if one is given. --lever and --brake hold those two levers, so that motors and brakes work. With --shots DIR it also saves a picture of each, --settle S waits longer before each.
/// --still stops the wind and the train and throws the same wear every time, so that two pictures can be compared pixel by pixel.
/// --turn DEGREES turns the views from the train by so much each second while the picture is taken, which ends at the angle that was asked for. With the
/// option --fixed-fps N of the engine this looks the same on every computer. --measure S measures for longer or, with 0, only takes the pictures,
/// so that a train that runs is at the same place every time.
/// Measure with --disable-vsync, because a hidden window is slowed down otherwise.
/// </summary>
public partial class ViewTour : Node3D
{
    private static readonly double Measure = Number("--measure") ?? 3; // s

    /// <param name="Numbers">Where the camera is, or how it looks from the train.</param>
    /// <param name="From">"cab", "chase" or null for a place beside the line.</param>
    private sealed record View(string Name, string? From, float[] Numbers);

    private readonly Func<double, Transform3D> _poseAt;
    private readonly CameraRig? _rig;
    private readonly List<View> _views;
    private readonly double _settle;
    private readonly Camera3D _camera = new() { Far = 5000, Near = 0.1f };

    private ViewTour(Func<double, Transform3D> poseAt, CameraRig? rig, List<View> views, double settle) => (_poseAt, _rig, _views, _settle) = (poseAt, rig, views, settle);

    /// <summary>Whether everything has to stand still, see above.</summary>
    public static bool IsStill => OS.GetCmdlineUserArgs().Contains("--still");

    private static double? Number(string option) => double.TryParse(Main.Option(option), CultureInfo.InvariantCulture, out var number) ? number : null;

    /// <summary>Metres along the line where the train starts, its speed in m/s and the two levers, if the command line says so.</summary>
    public static (double? At, double? Speed, double? Lever, double? Brake) Ride { get; } = (Number("--at"), Number("--speed"), Number("--lever"), Number("--brake"));

    /// <summary>The tour that was asked for on the command line, or null.</summary>
    /// <param name="poseAt">The place on the track at a distance along the line.</param>
    /// <param name="rig">The cameras of the train, if there is one.</param>
    public static ViewTour? FromCommandLine(Func<double, Transform3D> poseAt, CameraRig? rig = null)
    {
        if (Main.Option("--views") is not { } text) return null;
        var views = text.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(part =>
        {
            var (name, numbers) = part.Split(':') is [var n, var r] ? (n, r.Split(',')) : throw new FormatException($"Not a view: {part}");
            var from = numbers[0] is "cab" or "chase" ? numbers[0] : null;
            return new View(name.Trim(), from, numbers.Skip(from is null ? 0 : 1).Select(x => float.Parse(x, CultureInfo.InvariantCulture)).ToArray());
        }).ToList();
        return new ViewTour(poseAt, rig, views, Number("--settle") ?? 2.5);
    }

    public override void _Ready()
    {
        AddChild(_camera);
        _ = Run();
    }

    private async Task Run()
    {
        var viewport = GetViewport().GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(viewport, true);
        GD.Print($"Views at {GetViewport().GetVisibleRect().Size}, ready {Time.GetTicksMsec() / 1000.0:0.0} s after the start.");
        var directory = Main.Option("--shots");
        foreach (var view in _views)
        {
            var at = view.Numbers;
            Transform3D PlaceAt(double along) => _poseAt(along) * new Transform3D(Basis.FromEuler(new Vector3(Mathf.DegToRad(at[4]), Mathf.DegToRad(at[3]), 0)), new Vector3(at[1], at[2], 0));
            if (view.From is null)
            {
                _camera.Transform = PlaceAt(at[0]);
                _camera.Fov = at.Length > 5 ? at[5] : 60;
                _camera.Current = true;
            }
            else _rig?.Look(view.From == "cab", at.ElementAtOrDefault(0), at.ElementAtOrDefault(1), at.Length > 2 ? at[2] : null);
            await Wait(_settle);
            var (frames, start, gpu, cpu, worst, last) = (0, Time.GetTicksUsec(), 0.0, 0.0, 0.0, Time.GetTicksUsec());
            var speed = view.From is null && at.Length > 6 ? at[6] : 0;
            while (Time.GetTicksUsec() - start < (speed > 0 ? 10 : Measure) * 1e6)
            {
                if (speed > 0) _camera.Transform = PlaceAt(at[0] + speed * (Time.GetTicksUsec() - start) / 1e6);
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                frames++;
                (worst, last) = (Math.Max(worst, (Time.GetTicksUsec() - last) / 1e3), Time.GetTicksUsec());
                gpu += RenderingServer.ViewportGetMeasuredRenderTimeGpu(viewport);
                cpu += RenderingServer.ViewportGetMeasuredRenderTimeCpu(viewport);
            }
            var seconds = (Time.GetTicksUsec() - start) / 1e6;
            if (frames > 0) GD.Print(string.Create(CultureInfo.InvariantCulture,
                $"{view.Name}: {frames / seconds:0} fps, {seconds / frames * 1000:0.0} ms, GPU {gpu / frames:0.0} ms, CPU {cpu / frames:0.0} ms, longest frame {worst:0} ms, {Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame) / 1e6:0.00} M triangles, {Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame):0} draw calls, {Performance.GetMonitor(Performance.Monitor.RenderVideoMemUsed) / 1048576:0} MB video memory"));
            if (directory is null) continue;
            Directory.CreateDirectory(directory);
            if (view.From is not null && Number("--turn") is { } turn)
                for (var left = 12; left >= 0; left--)
                {
                    _rig?.Look(view.From == "cab", at.ElementAtOrDefault(0) - (float)(turn * GetProcessDeltaTime() * left), at.ElementAtOrDefault(1), at.Length > 2 ? at[2] : null);
                    await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                }
            GetViewport().GetTexture().GetImage().SavePng($"{directory}/{view.Name}.png");
        }
        GetTree().Quit();
    }

    // Also while everything stands still.
    private async Task Wait(double seconds) => await ToSignal(GetTree().CreateTimer(seconds, ignoreTimeScale: true), SceneTreeTimer.SignalName.Timeout);
}
