using Godot;
using Weltgleis.Game.Style;

namespace Weltgleis.Game;

/// <summary>A large button of the main menu: a sign at the top, what it is and a line about it at the bottom.</summary>
public partial class Tile : Button
{
    private const float Side = 22, Below = 24, Lines = 48;
    private readonly string _glyph, _about;

    private readonly bool _primary;

    public Tile(string glyph, string title, string about, bool primary = false)
    {
        (_glyph, _about, _primary, FocusMode, Text) = (glyph, about, primary, FocusModeEnum.None, title);
        // The title is drawn here, not in the middle of the tile. It stays the text of the button for TouchTest.
        foreach (var name in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_hover_pressed_color", "font_disabled_color" })
            AddThemeColorOverride(name, Colors.Transparent);
        ThemeTypeVariation = primary ? DesignTheme.PrimaryTile : DesignTheme.Tile;
        CustomMinimumSize = new Vector2(primary ? 420 : 0, 244);
        if (!primary) SizeFlagsHorizontal = SizeFlags.ExpandFill;
    }

    public override void _Draw()
    {
        var turned = GetDrawMode() is DrawMode.Hover or DrawMode.Pressed or DrawMode.HoverPressed;
        var colour = _primary ? Design.Colour.OnAccent : turned ? Design.Colour.Paper : Design.Colour.Ink;
        var (size, sign) = _primary ? (58, 64) : (26, 54);
        DrawString(Design.Icons, new Vector2(Side, 26 + Design.Icons.GetAscent(sign)), _glyph, fontSize: sign, modulate: colour);
        var bottom = Size.Y - Below - Lines;
        DrawString(Design.Bold, new Vector2(Side, bottom - 8), Text, fontSize: size, modulate: colour);
        DrawMultilineString(Design.Regular, new Vector2(Side, bottom + Design.Regular.GetAscent(DesignTheme.NoteText)), _about,
            width: Size.X - 2 * Side + 4, fontSize: DesignTheme.NoteText, maxLines: 2, modulate: colour);
    }
}
