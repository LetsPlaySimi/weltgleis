using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Weltgleis.Core.Interface;
using Weltgleis.Core.Protection;
using Weltgleis.Core.Signalling;
using Weltgleis.Core.Units;
using Weltgleis.Core.Variables;

namespace Weltgleis.Game.Driving;

/// <summary>
/// The track ahead as a line that runs out of the speedometer: the next lower limit, the next signal and the stop stand where they come. Below
/// it are the lamps of the train protection. Neither changes its size, whatever happens.
/// </summary>
internal sealed partial class TrackPlate : Control
{
    /// <summary>What comes, with distances in metres.</summary>
    public readonly record struct Ahead((double Speed, double Distance)? Limit, (Indication? State, double Distance)? Signal, string Stop, double StopDistance, Times? Times);

    /// <summary>The time now and the one at the stop, and how many minutes the train is late. Only with a timetable.</summary>
    public readonly record struct Times(string Now, string Stop, int Late);

    private sealed class Lamp(ProtectionLamp lamp, Variable variable, float place, float width)
    {
        public readonly ProtectionLamp Is = lamp;
        public readonly Variable Variable = variable;
        public readonly float Place = place, Width = width;
        public bool IsLit, IsMarked;
    }

    private enum Kind { Limit, Signal, Stop }

    // In points. The plate begins at the curve of the speedometer and fades out at its end.
    private const float Hollow = SpeedDial.Radius + 9, FadeFrom = 603, Fades = 250, Wide = FadeFrom + Fades;
    private const float Line = 58, Last = 623, Bright = 543, LineEnd = 703, Apart = 62, TimeAt = 18;
    private const float LampTop = 99, LampHeight = 25, LampGap = 8;
    private const int Letters = 17;

    private readonly ITrainProtection? _protection;
    private readonly List<Lamp> _lamps = [];
    private readonly bool _hasLimits;
    private readonly float _start, _limitPlace; // where the line begins, and where the speed that the protection allows stands
    private Ahead _ahead;
    private string _supervised = "";
    private bool _isLimitMarked;

    /// <summary>Where the plate stands beside a speedometer whose corner is at the origin.</summary>
    public Vector2 Beside { get; }

    public TrackPlate(ITrainProtection? protection, VariableRegistry registry)
    {
        _protection = protection;
        var lamps = protection?.Lamps ?? [];
        _hasLimits = lamps.Count > 0 && protection!.Controls.Any(c => c.Action == ProtectionAction.Release);
        var height = lamps.Count > 0 ? 136 : 98;
        var top = lamps.Count > 0 ? 130 : SpeedDial.Radius - height / 2;
        Beside = new Vector2(Mathf.Floor(CurveAt(top + height)), top);
        (Size, MouseFilter) = (new Vector2(Wide, height), MouseFilterEnum.Ignore);
        _start = Mathf.Round(CurveAt(top + Line) + 22 - Beside.X);

        var place = _start + 4;
        foreach (var lamp in lamps)
        {
            var width = Mathf.Ceil(Math.Max(38, HudPaint.WidthOf(HudPaint.Strong, lamp.Label, Letters) + 16));
            _lamps.Add(new Lamp(lamp, registry[lamp.Variable], place, width));
            place += width + LampGap;
        }
        _limitPlace = place;

        var glass = new ShaderMaterial { Shader = new Shader { Code = Glass } };
        glass.SetShaderParameter("colour", HudPaint.Back);
        glass.SetShaderParameter("middle", new Vector2(SpeedDial.Radius, SpeedDial.Radius) - Beside);
        glass.SetShaderParameter("hollow", Hollow);
        glass.SetShaderParameter("fade", new Vector2(FadeFrom, Fades));
        AddChild(new ColorRect { Size = Size, Material = glass, ShowBehindParent = true, MouseFilter = MouseFilterEnum.Ignore });
    }

    /// <summary>How far to the right the curve around the speedometer is at a height, both from the corner of the speedometer.</summary>
    private static float CurveAt(float height) => SpeedDial.Radius + Mathf.Sqrt(Hollow * Hollow - (height - SpeedDial.Radius) * (height - SpeedDial.Radius));

    public void Show(Ahead ahead)
    {
        ahead = ahead with
        {
            Limit = ahead.Limit is var (speed, far) ? (speed, Math.Round(far)) : null,
            Signal = ahead.Signal is var (state, away) ? (state, Math.Round(away)) : null,
            StopDistance = Math.Round(ahead.StopDistance),
        };
        var changed = ahead != _ahead;
        _ahead = ahead;

        var notice = _protection?.Notice;
        var isAnswered = false;
        foreach (var lamp in _lamps)
        {
            var (lit, marked) = (lamp.Variable.Value != 0, notice is { Urgent: true, Action: { } action } && action == lamp.Is.Answer);
            changed |= lit != lamp.IsLit || marked != lamp.IsMarked;
            (lamp.IsLit, lamp.IsMarked) = (lit, marked);
            isAnswered |= marked;
        }
        // If no lamp asks for an answer, it is the speed.
        var (isLimitMarked, supervised) = (notice is { Urgent: true } && !isAnswered, _protection?.SupervisedSpeed is { } most ? $"{SpeedConversion.ToKilometresPerHour(most):0}" : "");
        changed |= isLimitMarked != _isLimitMarked || supervised != _supervised;
        (_isLimitMarked, _supervised) = (isLimitMarked, supervised);
        if (changed) QueueRedraw();
    }

    public override void _Draw()
    {
        DrawLineAhead();
        foreach (var lamp in _lamps) DrawLamp(lamp);
        if (!_hasLimits) return;
        var place = new Rect2(_limitPlace, LampTop, LampHeight + 3, LampHeight);
        if (_supervised.Length > 0) HudPaint.Board(this, place.GetCenter(), _supervised, 27);
        if (!_isLimitMarked) return;
        if (_supervised.Length == 0) HudPaint.Write(this, HudPaint.Strong, new Vector2(place.GetCenter().X, LampTop + 18.5f), "–", Letters, Colors.White);
        Mark(place);
    }

    private void DrawLineAhead()
    {
        // The train, and the line that leaves it.
        var (clear, solid) = (HudPaint.White(0), Colors.White);
        DrawRect(new Rect2(_start, Line - 1.5f, Bright - _start, 3), solid);
        DrawPolygon([new(Bright, Line - 1.5f), new(LineEnd, Line - 1.5f), new(LineEnd, Line + 1.5f), new(Bright, Line + 1.5f)], [solid, clear, clear, solid]);
        DrawColoredPolygon([new(_start, Line - 8), new(_start + 14, Line), new(_start, Line + 8)], solid);

        var first = _start + 38;
        var things = new List<(Kind Kind, double Distance)>(3);
        if (_ahead.Limit is { } limit) things.Add((Kind.Limit, limit.Distance));
        if (_ahead.Signal is { } signal) things.Add((Kind.Signal, signal.Distance));
        if (_ahead.Stop is { Length: > 0 }) things.Add((Kind.Stop, _ahead.StopDistance));
        things.Sort((a, b) => a.Distance.CompareTo(b.Distance));
        Span<double> places = stackalloc double[things.Count];
        for (var i = 0; i < places.Length; i++) places[i] = first + (Last - first) * DisplayLayout.Along(things[i].Distance);
        DisplayLayout.Spread(places, Apart, first, Last);

        // Above the line the time: now where the train is, and the planned one at the stop.
        if (_ahead.Times is { } times) HudPaint.Write(this, HudPaint.Plain, new Vector2(_start, TimeAt), times.Now, Letters, Colors.White, HorizontalAlignment.Left);

        for (var i = 0; i < things.Count; i++)
        {
            var x = Mathf.Round((float)places[i]);
            HudPaint.Write(this, HudPaint.Plain, new Vector2(x, Line + 23), DisplayLayout.Write(things[i].Distance), Letters, Colors.White);
            if (things[i].Kind == Kind.Limit) HudPaint.Board(this, new Vector2(x, Line - 17), $"{_ahead.Limit!.Value.Speed:0}", 28);
            else if (things[i].Kind == Kind.Signal) DrawSignal(x, _ahead.Signal!.Value.State);
            else if (_ahead.Times is { } planned) DrawTime(x, planned);
            if (things[i].Kind == Kind.Stop) DrawStop(x, i == 0 ? _start + 20 : (float)places[i - 1] + 20, i == things.Count - 1 ? Wide - 60 : (float)places[i + 1] - 20);
        }
    }

    private void DrawTime(float x, Times times)
    {
        // Right above the board, but never over the clock.
        x = Math.Max(x - 9, _start + 48);
        HudPaint.Write(this, HudPaint.Strong, new Vector2(x, TimeAt), times.Stop, Letters, Colors.White, HorizontalAlignment.Left);
        if (times.Late > 0) HudPaint.Write(this, HudPaint.Strong, new Vector2(x + HudPaint.WidthOf(HudPaint.Strong, times.Stop, Letters) + 7, TimeAt), $"+{times.Late}", Letters, HudPaint.Amber, HorizontalAlignment.Left);
    }

    private void DrawSignal(float x, Indication? state)
    {
        var head = new Rect2(x - 10, Line - 37, 20, 34);
        DrawRect(head, Colors.Black);
        DrawRect(head, Colors.White, false, 1.5f);
        if (state is null) return;
        var (colour, height) = state switch { Indication.Stop => (HudPaint.Red, 10), Indication.Slow => (HudPaint.Amber, 24), _ => (HudPaint.Green, 24) };
        DrawCircle(new Vector2(x, head.Position.Y + height), 6, colour, antialiased: true);
    }

    /// <summary>The board where trains stop, with the name of the station on the side with more room.</summary>
    private void DrawStop(float x, float from, float to)
    {
        DrawRect(new Rect2(x - 9, Line - 29, 18, 26), Colors.White);
        HudPaint.Write(this, HudPaint.Strong, new Vector2(x, Line - 9.5f), "H", 20, Colors.Black);
        const int size = 19;
        var (left, right) = (x - 17 - from, to - x - 17);
        var isRight = right >= Math.Min(HudPaint.WidthOf(HudPaint.Plain, _ahead.Stop, size), left);
        var name = Fit(_ahead.Stop, size, isRight ? right : left);
        HudPaint.Write(this, HudPaint.Plain, new Vector2(x + (isRight ? 17 : -17), Line - 10), name, size, Colors.White, isRight ? HorizontalAlignment.Left : HorizontalAlignment.Right);
    }

    private static string Fit(string text, int size, float width)
    {
        if (HudPaint.WidthOf(HudPaint.Plain, text, size) <= width) return text;
        var length = text.Length - 1;
        while (length > 0 && HudPaint.WidthOf(HudPaint.Plain, text[..length].TrimEnd() + "…", size) > width) length--;
        return length < 3 ? "" : text[..length].TrimEnd() + "…";
    }

    /// <summary>A word while it is out, a lamp when it is lit.</summary>
    private void DrawLamp(Lamp lamp)
    {
        var place = new Rect2(lamp.Place, LampTop, lamp.Width, LampHeight);
        var colour = lamp.Is.Colour switch { LampColour.Blue => HudPaint.Blue, LampColour.Yellow => HudPaint.Amber, LampColour.Red => HudPaint.Red, _ => Colors.White };
        if (lamp.IsLit) DrawRect(place, colour);
        if (lamp.IsMarked) Mark(place);
        var ink = !lamp.IsLit ? HudPaint.White(lamp.IsMarked ? 1 : 0.5f) : lamp.Is.Colour is LampColour.Blue or LampColour.Red ? Colors.White : Colors.Black;
        HudPaint.Write(this, lamp.IsLit ? HudPaint.Strong : HudPaint.Plain, new Vector2(place.GetCenter().X, LampTop + 18.5f), lamp.Is.Label, Letters, ink);
    }

    /// <summary>A red frame marks what matters now. Nothing else appears.</summary>
    private void Mark(Rect2 place) => DrawRect(place.Grow(2.5f), HudPaint.Red, false, 3);

    private const string Glass = """
        shader_type canvas_item;
        uniform vec4 colour;
        uniform vec2 middle;
        uniform float hollow;
        uniform vec2 fade;
        varying vec2 place;
        void vertex() { place = VERTEX; }
        void fragment() {
            float outside = distance(place, middle) - hollow;
            COLOR = vec4(colour.rgb, colour.a * clamp(outside / fwidth(outside) + 0.5, 0.0, 1.0) * clamp(1.0 - (place.x - fade.x) / fade.y, 0.0, 1.0));
        }
        """;
}
