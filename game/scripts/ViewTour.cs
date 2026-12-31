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
/// to the right of the track and above the rails, the angles in degrees to the left and up, and the speed in m/s for a ride along the line. With --shots DIR it also
/// saves a picture of each. Measure with --disable-vsync, because a hidden window is slowed down otherwise.
/// </summary>
public partial class ViewTour : Node3D
{
    private const double Settle = 2.5, Measure = 3; // s

    private sealed record View(string Name, float[] Numbers);

    private readonly Func<double, Transform3D> _poseAt;
    private readonly List<View> _views;
    private readonly Camera3D _camera = new() { Far = 5000, Near = 0.1f };

    private ViewTour(Func<double, Transform3D> poseAt, List<View> views) => (_poseAt, _views) = (poseAt, views);

    /// <summary>The tour that was asked for on the command line, or null.</summary>
    /// <param name="poseAt">The place on the track at a distance along the line.</param>
    public static ViewTour? FromCommandLine(Func<double, Transform3D> poseAt)
    {
        if (Main.Option("--views") is not { } text) return null;
        var views = text.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(part =>
        {
            var (name, numbers) = part.Split(':') is [var n, var r] ? (n, r) : throw new FormatException($"Not a view: {part}");
            return new View(name.Trim(), numbers.Split(',').Select(x => float.Parse(x, CultureInfo.InvariantCulture)).ToArray());
        }).ToList();
        return new ViewTour(poseAt, views);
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
            _camera.Transform = PlaceAt(at[0]);
            _camera.Fov = at.Length > 5 ? at[5] : 60;
            _camera.Current = true;
            await Wait(Settle);
            var (frames, start, gpu, worst, last) = (0, Time.GetTicksUsec(), 0.0, 0.0, Time.GetTicksUsec());
            var speed = at.Length > 6 ? at[6] : 0;
            while (Time.GetTicksUsec() - start < (speed > 0 ? 10 : Measure) * 1e6)
            {
                if (speed > 0) _camera.Transform = PlaceAt(at[0] + speed * (Time.GetTicksUsec() - start) / 1e6);
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                frames++;
                (worst, last) = (Math.Max(worst, (Time.GetTicksUsec() - last) / 1e3), Time.GetTicksUsec());
                gpu += RenderingServer.ViewportGetMeasuredRenderTimeGpu(viewport);
            }
            var seconds = (Time.GetTicksUsec() - start) / 1e6;
            GD.Print(string.Create(CultureInfo.InvariantCulture,
                $"{view.Name}: {frames / seconds:0} fps, GPU {gpu / frames:0.0} ms, longest frame {worst:0} ms, {Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame) / 1e6:0.00} M triangles, {Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame):0} draw calls, {Performance.GetMonitor(Performance.Monitor.RenderVideoMemUsed) / 1048576:0} MB video memory, {Performance.GetMonitor(Performance.Monitor.RenderTextureMemUsed) / 1048576:0} MB of it textures"));
            if (directory is null) continue;
            Directory.CreateDirectory(directory);
            GetViewport().GetTexture().GetImage().SavePng($"{directory}/{view.Name}.png");
        }
        GetTree().Quit();
    }

    private async Task Wait(double seconds) => await ToSignal(GetTree().CreateTimer(seconds), SceneTreeTimer.SignalName.Timeout);
}
