using System;
using Godot;

namespace Weltgleis.Game;

/// <summary>
/// Keeps the game at 60 pictures per second if the player lets it choose the resolution: when the graphics card is too slow, the world is
/// drawn with fewer pixels and made larger again with sharpened edges (FSR 1, which looks at one picture only and so smears nothing).
/// Writing, buttons and the map keep all pixels.
/// </summary>
internal sealed partial class ResolutionKeeper : Node
{
    private static readonly int[] Steps = [100, 85, 77, 67]; // percent, less would show
    private const double Budget = 15.8, Room = 13.2;             // ms for a picture, and what it may need at most with the next higher step
    private const double Look = 1.5, Calm = 12, Start = 6;       // s over which it is measured, before it is raised again, and while the world is still being loaded

    private int _step;
    private double _time = -Start, _sum, _frames, _sinceChange;

    public static void Set(Viewport viewport, int percent)
    {
        var mode = percent >= 100 ? Viewport.Scaling3DModeEnum.Bilinear : Viewport.Scaling3DModeEnum.Fsr;
        if (viewport.Scaling3DMode != mode) viewport.Scaling3DMode = mode;
        if (Math.Abs(viewport.Scaling3DScale - percent / 100f) > 0.001f) viewport.Scaling3DScale = percent / 100f;
        viewport.FsrSharpness = 0.3f;
    }

    public override void _Ready() => RenderingServer.ViewportSetMeasureRenderTime(GetViewport().GetViewportRid(), true);

    public override void _Process(double delta)
    {
        // Pictures that are compared and measured need the same size every time.
        if (Graphics.Current.Resolution != 0 || Main.Option("--views") is not null) return;
        // A hitch says nothing about the graphics card.
        if (delta > 0.25) return;
        if ((_time += delta) < 0) return;
        (_frames, _sinceChange) = (_frames + 1, _sinceChange + delta);
        _sum += RenderingServer.ViewportGetMeasuredRenderTimeGpu(GetViewport().GetViewportRid());
        if (_time < Look) return;
        var (card, picture) = (_sum / _frames, _time / _frames * 1000);
        (_time, _sum, _frames) = (0, 0, 0);
        // Fewer pixels only help if it is the graphics card that is late.
        if (picture > 1000 / 57.0 && card > Budget * 0.8 && _step < Steps.Length - 1) Change(_step + 1);
        else if (_step > 0 && _sinceChange > Calm && card * Math.Pow((double)Steps[_step - 1] / Steps[_step], 2) < Room) Change(_step - 1);
    }

    private void Change(int step)
    {
        (_step, _sinceChange) = (step, 0);
        Set(GetViewport(), Steps[step]);
    }
}
