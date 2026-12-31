using Godot;
using Weltgleis.Game.Style;

namespace Weltgleis.Game;

/// <summary>A station that the route passes, with its number on a line that joins them.</summary>
public partial class StopRow : HBoxContainer
{
    private const float Square = 56, High = 92;
    private readonly int _number;
    private readonly bool _first, _last;

    public StopRow(int number, string what, string name, bool first, bool last, Button remove)
    {
        (_number, _first, _last) = (number, first, last);
        CustomMinimumSize = new Vector2(0, High);
        AddThemeConstantOverride("separation", 18);
        AddChild(new Control { CustomMinimumSize = new Vector2(Square, 0), MouseFilter = MouseFilterEnum.Ignore });
        var words = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ShrinkCenter };
        words.AddThemeConstantOverride("separation", 0);
        words.AddChild(new Label { Text = what, ThemeTypeVariation = DesignTheme.Note });
        words.AddChild(new Label { Text = name, ThemeTypeVariation = DesignTheme.Strong, ClipText = true, CustomMinimumSize = new Vector2(100, 0) });
        AddChild(words);
        remove.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        AddChild(remove);
    }

    public override void _Draw()
    {
        var (ink, paper) = (Design.Colour.Ink, Design.Colour.Paper);
        var middle = Size.Y / 2;
        // Across the gap to the next row as well.
        DrawRect(new Rect2(Square / 2 - 5, _first ? middle : -6, 10, (_first ? 0 : middle + 6) + (_last ? 0 : middle + 6)), ink);
        DrawRect(new Rect2(0, middle - Square / 2, Square, Square), ink);
        DrawRect(new Rect2(5, middle - Square / 2 + 5, Square - 10, Square - 10), paper);
        var font = Design.Bold;
        var text = _number.ToString();
        DrawString(font, new Vector2((Square - font.GetStringSize(text, fontSize: 24).X) / 2, middle + 9), text, fontSize: 24, modulate: ink);
    }
}

/// <summary>A line of the list of stations, with a plus to take it.</summary>
public partial class PickRow : Button
{
    public PickRow(string name)
    {
        (Text, ThemeTypeVariation, FocusMode, Alignment) = (name, DesignTheme.Line, FocusModeEnum.None, HorizontalAlignment.Left);
        (ClipText, CustomMinimumSize) = (true, new Vector2(0, 66));
    }

    public override void _Draw()
    {
        var turned = GetDrawMode() is DrawMode.Hover or DrawMode.Pressed or DrawMode.HoverPressed;
        var colour = GetDrawMode() is DrawMode.Pressed or DrawMode.HoverPressed ? Design.Colour.OnStrong : turned ? Design.Colour.Paper : Design.Colour.Ink;
        DrawString(Design.Icons, new Vector2(Size.X - 40, Size.Y / 2 + 9), Glyph.Plus, fontSize: 26, modulate: colour);
    }
}
