using Godot;

namespace Weltgleis.Game.Style;

/// <summary>
/// A button with a sign in front of its text, or with a sign alone. The sign is a letter of the icon font, so that it is
/// sharp at every size and has the colour of the text.
/// </summary>
public partial class IconButton : Button
{
    private const float Apart = 14; // between the sign and the text, as in the theme
    private readonly int _size;
    private string _glyph = "";

    public IconButton(string glyph, string text = "", int size = 26)
    {
        (_size, Text, FocusMode) = (size, text, FocusModeEnum.None);
        Glyph = glyph;
        if (text.Length == 0) CustomMinimumSize = new Vector2(72, 72);
    }

    public string Glyph
    {
        get => _glyph;
        set
        {
            _glyph = value;
            // An empty picture keeps the room free that the sign is drawn into.
            if (Text.Length > 0) Icon = value.Length > 0 ? Room(_size) : null;
            QueueRedraw();
        }
    }

    private static ImageTexture Room(int size)
    {
        var texture = ImageTexture.CreateFromImage(Image.CreateEmpty(1, 1, false, Image.Format.Rgba8));
        texture.SetSizeOverride(new Vector2I(size + 4, size));
        return texture;
    }

    public override void _Draw()
    {
        if (_glyph.Length == 0) return;
        var font = Design.Icons;
        var colour = GetThemeColor(GetDrawMode() switch
        {
            DrawMode.Pressed => "font_pressed_color",
            DrawMode.Hover => "font_hover_color",
            DrawMode.HoverPressed => "font_hover_pressed_color",
            DrawMode.Disabled => "font_disabled_color",
            _ => "font_color",
        });
        var width = font.GetStringSize(_glyph, fontSize: _size).X;
        var middle = Size.Y / 2 + (font.GetAscent(_size) - font.GetDescent(_size)) / 2;
        var left = (Size.X - width) / 2;
        if (Text.Length > 0)
        {
            var frame = GetThemeStylebox("normal");
            var (before, after) = (frame.GetMargin(Side.Left), frame.GetMargin(Side.Right));
            left = before + 2;
            if (Alignment == HorizontalAlignment.Center)
            {
                var text = GetThemeFont("font").GetStringSize(Text, fontSize: GetThemeFontSize("font_size")).X;
                left += Mathf.Max(0, (Size.X - before - after - (_size + 4) - Apart - text) / 2);
            }
        }
        DrawString(font, new Vector2(Mathf.Round(left), Mathf.Round(middle)), _glyph, fontSize: _size, modulate: colour);
    }
}
