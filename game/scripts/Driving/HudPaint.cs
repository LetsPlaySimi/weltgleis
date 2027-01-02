using Godot;
using Weltgleis.Game.Style;

namespace Weltgleis.Game.Driving;

/// <summary>
/// What the parts of the display over the game have in common. It is white on dark glass; a colour means that something is on or wrong, so
/// that it stands out.
/// </summary>
internal static class HudPaint
{
    public static readonly Color Back = new("07090b", 0.78f), Red = new("e2001a"), Amber = new("ffa000"), Green = new("00a83c"), Blue = new("0058b0");

    public static Font Plain => Design.Din;
    public static Font Strong => Design.DinBold;

    public static Color White(float strength) => new(1, 1, 1, strength);

    public static float WidthOf(Font font, string text, int size) => font.GetStringSize(text, fontSize: size).X;

    /// <summary>Writes with the middle, or the start or the end, of the line at a place.</summary>
    public static void Write(CanvasItem on, Font font, Vector2 at, string text, int size, Color colour, HorizontalAlignment align = HorizontalAlignment.Center)
    {
        var width = align == HorizontalAlignment.Left ? 0 : WidthOf(font, text, size);
        on.DrawString(font, at - new Vector2(align == HorizontalAlignment.Center ? width / 2 : width, 0), text, fontSize: size, modulate: colour);
    }

    /// <summary>A speed as it stands beside the track: a square board.</summary>
    public static void Board(CanvasItem on, Vector2 middle, string speed, float side)
    {
        var place = new Rect2(middle - new Vector2(side, side) / 2, side, side);
        on.DrawRect(place, Colors.White);
        on.DrawRect(place.Grow(-2), Colors.Black, false, 2);
        Write(on, Strong, middle + new Vector2(0, side * 0.2f), speed, Mathf.RoundToInt(side * 0.56f), Colors.Black);
    }
}
