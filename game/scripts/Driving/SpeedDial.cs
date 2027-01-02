using System;
using Godot;
using Weltgleis.Core.Interface;

namespace Weltgleis.Game.Driving;

/// <summary>The speed, as an arc and as a number, with the limit at its place on the scale, and below it what the levers do.</summary>
internal sealed partial class SpeedDial : Control
{
    /// <param name="Limit">km/h, 0 if it is unknown.</param>
    /// <param name="Next">The lower limit that is coming, or null.</param>
    /// <param name="Lever">From -1, the whole brake, to 1, full power.</param>
    public readonly record struct Reading(double Speed, double Limit, double? Next, double Lever, string Caption);

    /// <summary>Half the size of the plate.</summary>
    public const float Radius = 170;

    private const float Arc = 152, Start = -135, Turn = 270, Tolerance = 3; // points, degrees, degrees, km/h
    private const int Steps = 5;
    private static readonly Vector2 Middle = new(Radius, Radius);

    private readonly double _last;
    private Reading _reading;

    /// <param name="fastest">What the train may do at most in km/h, 0 if that is unknown.</param>
    public SpeedDial(double fastest)
    {
        _last = DisplayLayout.LastFigure(fastest);
        (Size, MouseFilter) = (new Vector2(2 * Radius, 2 * Radius), MouseFilterEnum.Ignore);
    }

    public void Show(Reading reading)
    {
        // A tenth of what can be seen.
        reading = reading with { Speed = Math.Round(Math.Abs(reading.Speed), 1), Lever = Math.Round(reading.Lever, 2) };
        if (reading == _reading) return;
        _reading = reading;
        QueueRedraw();
    }

    private float AngleOf(double speed) => Start + Turn * (float)Math.Clamp(speed / _last, 0, 1);

    private static Vector2 Place(float radius, float degrees) => Middle + Vector2.Up.Rotated(Mathf.DegToRad(degrees)) * radius;

    private void DrawBand(float radius, double from, double to, Color colour, float width)
    {
        // Godot counts from the right, the scale from the top.
        var (start, end) = (Mathf.DegToRad(AngleOf(from) - 90), Mathf.DegToRad(AngleOf(to) - 90));
        // Pieces that are shorter than wide would spoil the smooth edge.
        if (end - start > 0.001f) DrawArc(Middle, radius, start, end, 2 + (int)((end - start) * 11), colour, width, true);
    }

    public override void _Draw()
    {
        var (speed, limit, next, lever, caption) = _reading;
        DrawCircle(Middle, Radius, HudPaint.Back, antialiased: true);

        // ---- Thick as far as the speed goes, a thread for the rest
        DrawBand(Arc, 0, _last, HudPaint.White(0.4f), 2);
        for (var s = 0; s <= _last; s += 10)
        {
            var angle = AngleOf(s);
            DrawLine(Place(Arc, angle), Place(Arc - (s % 20 == 0 ? 10 : 6), angle), HudPaint.White(0.55f), 2, true);
            if (s % 20 == 0) HudPaint.Write(this, HudPaint.Plain, Place(Arc - 28, angle) + new Vector2(0, 6), $"{s}", 17, HudPaint.White(0.8f));
        }
        DrawBand(Arc - 1, 0, speed, limit > 0 && speed > limit + Tolerance ? HudPaint.Red : Colors.White, 12);
        if (next is { } lower) DrawLine(Place(Arc + 7, AngleOf(lower)), Place(Arc - 10, AngleOf(lower)), HudPaint.Amber, 5, true);
        if (limit > 0) HudPaint.Board(this, Place(Arc + 15, AngleOf(limit)).Round(), $"{limit:0}", 30);

        HudPaint.Write(this, HudPaint.Strong, Middle + new Vector2(0, 24), $"{speed:0}", 78, Colors.White);
        HudPaint.Write(this, HudPaint.Plain, Middle + new Vector2(0, 46), "km/h", 16, HudPaint.White(0.75f));

        // ---- Steps to the left for the brake and to the right for power
        for (var i = 0; i < Steps; i++)
            foreach (var side in new[] { -1, 1 })
            {
                var share = (float)Math.Clamp(lever * side * Steps - i, 0, 1);
                DrawRect(new Rect2(Middle + new Vector2(side < 0 ? -15 - 13 * i : 4 + 13 * i, 82), 11, 7), HudPaint.White(0.22f + 0.78f * share));
            }
        HudPaint.Write(this, HudPaint.Plain, Middle + new Vector2(0, 107), caption, 16, HudPaint.White(0.85f));
    }
}
