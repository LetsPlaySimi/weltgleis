using System;
using Godot;
using Weltgleis.Core.Signalling;
using Weltgleis.Game.Style;

namespace Weltgleis.Game.Driving;

/// <summary>The speed limit as it stands beside the track: a square sign.</summary>
internal partial class LimitSign : Control
{
    private string _value = "";

    public LimitSign(float side) => (CustomMinimumSize, SizeFlagsVertical) = (new Vector2(side, side), SizeFlags.ShrinkCenter);

    public string Value
    {
        get => _value;
        set
        {
            if (value == _value) return;
            _value = value;
            QueueRedraw();
        }
    }

    public override void _Draw()
    {
        var side = Size.Y;
        DrawRect(new Rect2(0, 0, side, side), Colors.White);
        DrawRect(new Rect2(3, 3, side - 6, side - 6), Colors.Black);
        DrawRect(new Rect2(9, 9, side - 18, side - 18), Colors.White);
        var (font, size) = (Design.CondensedBold, (int)(side * (_value.Length > 2 ? 0.44f : 0.52f)));
        var width = font.GetStringSize(_value, fontSize: size).X;
        DrawString(font, new Vector2(Mathf.Round((side - width) / 2), Mathf.Round((side + font.GetAscent(size) - font.GetDescent(size)) / 2)), _value, fontSize: size, modulate: Colors.Black);
    }
}

/// <summary>What the next signal shows, as lamps.</summary>
internal partial class SignalLamp : Control
{
    private static readonly Color Out = new("2a3040"), RedLight = new("ff4b3e"), YellowLight = new("ffc21f"), GreenLight = new("39d27a");
    private Indication? _state;

    public SignalLamp() => (CustomMinimumSize, SizeFlagsVertical) = (new Vector2(30, 52), SizeFlags.ShrinkCenter);

    public Indication? State
    {
        get => _state;
        set
        {
            if (value == _state) return;
            _state = value;
            QueueRedraw();
        }
    }

    public override void _Draw()
    {
        DrawRect(new Rect2(Vector2.Zero, Size), Colors.Black);
        var (upper, lower) = _state switch
        {
            Indication.Stop => (RedLight, Out),
            Indication.Slow => (GreenLight, YellowLight),
            Indication.Proceed => (GreenLight, Out),
            _ => (Out, Out),
        };
        DrawCircle(new Vector2(15, 15), 8.5f, upper, antialiased: true);
        DrawCircle(new Vector2(15, 37), 8.5f, lower, antialiased: true);
    }
}

/// <summary>Where the combined lever stands: to the right is traction, to the left the electric brake.</summary>
internal partial class LeverGauge : Control
{
    private float _value;

    public LeverGauge() => CustomMinimumSize = new Vector2(220, 20);

    public float Value
    {
        set
        {
            if (Math.Abs(value - _value) < 0.001f) return;
            _value = value;
            QueueRedraw();
        }
    }

    public override void _Draw()
    {
        var middle = Size.X / 2;
        DrawRect(new Rect2(0, 6, Size.X, 8), new Color(1, 1, 1, 0.3f));
        DrawRect(new Rect2(Math.Min(middle, middle + _value * middle), 6, Math.Abs(_value) * middle, 8), Colors.White);
        DrawRect(new Rect2(middle - 1.5f, 0, 3, 20), Colors.White);
    }
}
