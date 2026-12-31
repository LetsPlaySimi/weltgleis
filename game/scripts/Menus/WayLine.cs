using System;
using Godot;
using Weltgleis.Game.Style;
using Weltgleis.Game.Trains;

namespace Weltgleis.Game;

/// <summary>A line with its stations, lying: ticks across the track, the names below. It can also show how far something is.</summary>
public partial class WayLine : Control
{
    private readonly string[] _stops;
    private readonly float _thick;
    private readonly int _size;
    private double? _progress;
    private SideView? _train;

    /// <param name="stops">From one end to the other. Names that do not fit are left out.</param>
    public WayLine(string[] stops, float thick = 10, int size = DesignTheme.NoteText)
    {
        (_stops, _thick, _size, MouseFilter) = (stops, thick, size, MouseFilterEnum.Ignore);
        CustomMinimumSize = new Vector2(100, thick * 2.6f + size * 1.5f);
    }

    /// <summary>From 0 to 1: that much of the line is done, and the train stands there. Track, ticks and names are white then.</summary>
    public double? Progress
    {
        get => _progress;
        set
        {
            if (_progress == value) return;
            _progress = value;
            QueueRedraw();
        }
    }

    /// <summary>What runs along the line. It needs room above.</summary>
    public SideView? Train
    {
        set
        {
            _train = value;
            QueueRedraw();
        }
    }

    public override void _Draw()
    {
        const float Vehicle = 11; // pixels per metre
        var loading = _progress is not null;
        var top = _train is null ? 0 : VehicleDrawing.Height * Vehicle - _thick * 1.8f;
        var (rail, ink) = loading ? (new Color(1, 1, 1, 0.3f), Colors.White) : (Design.Colour.Strong, Design.Colour.Ink);
        var done = loading ? (float)(_progress ?? 0) * Size.X : 0;
        var middle = top + _thick * 1.3f;
        DrawRect(new Rect2(0, middle - _thick / 2, Size.X, _thick), rail);
        DrawRect(new Rect2(0, middle - _thick / 2, done, _thick), Design.Colour.Accent);

        var font = Design.Medium;
        var taken = 0f;
        for (var i = 0; i < _stops.Length; i++)
        {
            var at = _stops.Length == 1 ? _thick : _thick + i * (Size.X - 2 * _thick) / (_stops.Length - 1);
            var tick = loading ? at <= done ? Design.Colour.Accent : Colors.White : ink;
            DrawRect(new Rect2(at - _thick / 2.5f, top, _thick * 0.8f, _thick * 2.6f), tick);

            var width = font.GetStringSize(_stops[i], fontSize: _size).X;
            var left = i == 0 ? 0 : i == _stops.Length - 1 ? Size.X - width : at - width / 2;
            var last = font.GetStringSize(_stops[^1], fontSize: _size).X;
            // The ends are always named; in between only where there is room.
            if (i > 0 && i < _stops.Length - 1 && (left < taken + 16 || left + width > Size.X - last - 16)) continue;
            DrawString(font, new Vector2(left, top + _thick * 2.6f + font.GetAscent(_size) + 2), _stops[i], fontSize: _size, modulate: ink);
            taken = left + width;
        }

        if (_train is not { } train) return;
        var length = (float)train.Shape.Length * Vehicle;
        var front = Math.Clamp(done - length, 0, Math.Max(0, Size.X - length));
        VehicleDrawing.Draw(this, new Vector2(front, middle), Vehicle, train, turned: true);
    }
}
