using System;
using Godot;

namespace Weltgleis.Game.Style;

/// <summary>Writes a <see cref="Design.Palette"/> into a theme of Godot.</summary>
internal static class DesignTheme
{
    // Kinds of controls that a control can ask for with ThemeTypeVariation.
    public const string Primary = "Primary", Danger = "Danger", Quiet = "Quiet", Line = "Line", Small = "Small", Tool = "Tool", Solid = "Solid";
    public const string Title = "Title", PageTitle = "PageTitle", Heading = "Heading", Strong = "Strong", Note = "Note";
    public const string Tile = "Tile", PrimaryTile = "PrimaryTile", Row = "Row", OnAccent = "OnAccent";
    public const string Bare = "Bare", Sign = "Sign", Hud = "Hud", Framed = "Framed", Card = "Card", Cap = "Cap", Head = "Head";
    public const string Item = "Item", ItemOn = "ItemOn", Band = "Band", Chip = "Chip", Warning = "Warning", Marked = "Marked", Go = "Go";

    public const int Text = 22, ButtonText = 24, NoteText = 19;

    private static readonly string[] States = ["normal", "hover", "pressed", "disabled", "hover_pressed"];

    public static Theme Make(Design.Palette c)
    {
        var theme = new Theme { DefaultFont = Design.Medium, DefaultFontSize = Text };
        var w = c.Border;
        var faded = new Color(c.Ink, 0.4f);

        // ---- Buttons: square blocks
        var normal = Box(c.Paper, c.Ink, w, 24, 20);
        var inverted = Box(c.Ink, c.Ink, w, 24, 20);
        var strong = Box(c.Strong, c.Strong, w, 24, 20);
        foreach (var type in new[] { "Button", "OptionButton" })
            Button(theme, type, Design.Bold, ButtonText,
                (normal, c.Ink), (inverted, c.Paper), (strong, c.OnStrong), (Box(c.Paper, faded, w, 24, 20), faded), (strong, c.OnStrong));
        theme.SetConstant("h_separation", "Button", 14);
        theme.SetConstant("h_separation", "OptionButton", 14);
        theme.SetConstant("arrow_margin", "OptionButton", 18);
        theme.SetConstant("modulate_arrow", "OptionButton", 1);

        var accent = Box(c.Accent, c.Accent, w, 24, 20);
        theme.SetTypeVariation(Primary, "Button");
        Button(theme, Primary, Design.Bold, ButtonText,
            (accent, c.OnAccent), (inverted, c.Paper), (accent, c.OnAccent),
            (Box(new Color(c.Accent, 0.4f), new Color(c.Accent, 0), w, 24, 20), new Color(c.OnAccent, 0.7f)), (accent, c.OnAccent));

        theme.SetTypeVariation(Solid, "Button");
        Button(theme, Solid, Design.Bold, ButtonText,
            (strong, c.OnStrong), (inverted, c.Paper), (strong, c.OnStrong), (Box(new Color(c.Strong, 0.4f), new Color(c.Strong, 0), w, 24, 20), new Color(c.OnStrong, 0.7f)), (strong, c.OnStrong));

        var red = Box(Design.Red, Design.Red, w, 24, 20);
        theme.SetTypeVariation(Danger, "Button");
        Button(theme, Danger, Design.Bold, ButtonText, (red, Colors.White), (red, Colors.White), (red, Colors.White), (red, Colors.White), (red, Colors.White));

        var clear = Box(Colors.Transparent, Colors.Transparent, w, 16, 20);
        theme.SetTypeVariation(Quiet, "Button");
        Button(theme, Quiet, Design.Bold, ButtonText,
            (clear, c.Ink), (Box(Colors.Transparent, c.Ink, w, 16, 20), c.Ink), (strong, c.OnStrong), (clear, faded), (strong, c.OnStrong));

        // A line of a list: only a rule below it.
        var line = Under(c.Paper, c.Ink, 16, 14);
        theme.SetTypeVariation(Line, "Button");
        Button(theme, Line, Design.SemiBold, Text,
            (line, c.Ink), (Under(c.Ink, c.Ink, 16, 14), c.Paper), (Under(c.Strong, c.Ink, 16, 14), c.OnStrong), (line, faded), (Under(c.Strong, c.Ink, 16, 14), c.OnStrong));

        var small = Box(c.Paper, c.Ink, w, 16, 10);
        theme.SetTypeVariation(Small, "Button");
        Button(theme, Small, Design.Bold, NoteText + 1,
            (small, c.Ink), (Box(c.Ink, c.Ink, w, 16, 10), c.Paper), (Box(c.Strong, c.Strong, w, 16, 10), c.OnStrong),
            (Box(c.Paper, faded, w, 16, 10), faded), (Box(c.Strong, c.Strong, w, 16, 10), c.OnStrong));

        var tool = Box(Design.Tool, Colors.Transparent, 0, 14, 12);
        var lit = Box(Colors.White, Colors.Transparent, 0, 14, 12);
        theme.SetTypeVariation(Tool, "Button");
        Button(theme, Tool, Design.Bold, NoteText,
            (tool, Colors.White), (Box(new Color(0, 0, 0, 0.75f), Colors.Transparent, 0, 14, 12), Colors.White), (lit, Colors.Black), (tool, new Color(1, 1, 1, 0.4f)), (lit, Colors.Black));

        // As small as the others around it, and the one that is meant.
        var go = Box(c.Accent, c.Accent, w, 16, 10);
        theme.SetTypeVariation(Go, "Button");
        Button(theme, Go, Design.Bold, NoteText + 1,
            (go, c.OnAccent), (Box(c.Ink, c.Ink, w, 16, 10), c.Paper), (go, c.OnAccent), (go, c.OnAccent), (go, c.OnAccent));

        theme.SetTypeVariation(Tile, "Button");
        Button(theme, Tile, Design.Bold, 26, (normal, c.Ink), (inverted, c.Paper), (inverted, c.Paper), (normal, faded), (inverted, c.Paper));
        var frame = Box(c.Accent, c.Ink, w, 24, 20);
        theme.SetTypeVariation(PrimaryTile, "Button");
        Button(theme, PrimaryTile, Design.Bold, 58, (accent, c.OnAccent), (frame, c.OnAccent), (frame, c.OnAccent), (accent, c.OnAccent), (frame, c.OnAccent));

        // A line of a list that stays chosen: the mark at its side is drawn by the row itself.
        var row = Under(c.Paper, c.Ink, 24, 14);
        theme.SetTypeVariation(Row, "Button");
        Button(theme, Row, Design.SemiBold, Text, (row, c.Ink), (row, c.Ink), (row, c.Ink), (row, faded), (row, c.Ink));

        var onAccent = Box(Colors.Transparent, Colors.Transparent, w, 8, 4);
        var onAccentUnder = Box(Colors.Transparent, c.OnAccent, w, 8, 4);
        theme.SetTypeVariation(OnAccent, "Button");
        Button(theme, OnAccent, Design.SemiBold, NoteText, (onAccent, c.OnAccent), (onAccentUnder, c.OnAccent), (onAccentUnder, c.OnAccent), (onAccent, c.OnAccent), (onAccentUnder, c.OnAccent));

        // ---- Labels
        theme.SetColor("font_color", "Label", c.Ink);
        theme.SetConstant("line_spacing", "Label", 2);
        Label(theme, Title, Design.Bold, 52, c.Ink);
        Label(theme, Heading, Design.Bold, 30, c.Ink);
        Label(theme, Strong, Design.Bold, 24, c.Ink);
        Label(theme, PageTitle, Design.Bold, 40, c.Ink);
        Label(theme, Note, Design.Regular, NoteText, c.Ink);

        // ---- Panels
        theme.SetStylebox("panel", "PanelContainer", Box(c.Paper, c.Ink, w, 16, 14));
        theme.SetTypeVariation(Bare, "PanelContainer");
        theme.SetStylebox("panel", Bare, Box(c.Paper, Colors.Transparent, 0, 0, 0));
        theme.SetTypeVariation(Sign, "PanelContainer");
        theme.SetStylebox("panel", Sign, SignBox(c));
        theme.SetTypeVariation(Hud, "PanelContainer");
        theme.SetStylebox("panel", Hud, Box(Driving.HudPaint.Back, Colors.Transparent, 0, 20, 10));
        theme.SetTypeVariation(Framed, "PanelContainer");
        theme.SetStylebox("panel", Framed, Box(c.Paper, c.Ink, w, w, w));
        theme.SetTypeVariation(Card, "PanelContainer");
        theme.SetStylebox("panel", Card, Box(c.Paper, c.Ink, w, 32, 26));
        theme.SetTypeVariation(Cap, "PanelContainer");
        theme.SetStylebox("panel", Cap, Box(c.Paper, c.Ink, w, 10, 4));
        var head = Box(c.Paper, c.Ink, 0, 32, 4);
        head.BorderWidthBottom = w;
        theme.SetTypeVariation(Head, "PanelContainer");
        theme.SetStylebox("panel", Head, head);
        theme.SetTypeVariation(Item, "PanelContainer");
        theme.SetStylebox("panel", Item, Box(c.Paper, c.Ink, w, 14, 10));
        theme.SetTypeVariation(ItemOn, "PanelContainer");
        theme.SetStylebox("panel", ItemOn, Box(c.Paper, c.Accent, w + 5, 14, 10));
        theme.SetTypeVariation(Band, "PanelContainer");
        theme.SetStylebox("panel", Band, Box(c.Ink, c.Ink, 0, 22, 12));
        theme.SetTypeVariation(Chip, "PanelContainer");
        theme.SetStylebox("panel", Chip, Box(c.Paper, c.Ink, 2, 12, 4));
        theme.SetTypeVariation(Warning, "PanelContainer");
        theme.SetStylebox("panel", Warning, Box(Design.Amber, Design.Amber, 0, 16, 8));
        theme.SetTypeVariation(Marked, "PanelContainer");
        theme.SetStylebox("panel", Marked, Box(c.Paper, c.Accent, w + 1, 28, 12));

        // ---- Fields
        theme.SetStylebox("normal", "LineEdit", Box(c.Paper, c.Ink, w, 20, 18));
        theme.SetStylebox("read_only", "LineEdit", Box(c.Paper, faded, w, 20, 18));
        theme.SetStylebox("focus", "LineEdit", Box(Colors.Transparent, c.Accent, w + 2, 20, 18));
        theme.SetColor("font_color", "LineEdit", c.Ink);
        theme.SetColor("font_uneditable_color", "LineEdit", faded);
        theme.SetColor("font_placeholder_color", "LineEdit", new Color(c.Ink, 0.55f));
        theme.SetColor("caret_color", "LineEdit", c.Ink);
        theme.SetColor("font_selected_color", "LineEdit", c.OnAccent);
        theme.SetColor("selection_color", "LineEdit", c.Accent);
        theme.SetColor("clear_button_color", "LineEdit", c.Ink);
        theme.SetColor("clear_button_color_pressed", "LineEdit", c.Accent);

        theme.SetStylebox("panel", "PopupMenu", Box(c.Paper, c.Ink, w, 8, 8));
        theme.SetStylebox("hover", "PopupMenu", Box(c.Ink, c.Ink, 0, 12, 0));
        theme.SetStylebox("separator", "PopupMenu", new StyleBoxLine { Color = c.Ink, Thickness = w });
        theme.SetColor("font_color", "PopupMenu", c.Ink);
        theme.SetColor("font_hover_color", "PopupMenu", c.Paper);
        theme.SetColor("font_disabled_color", "PopupMenu", faded);
        theme.SetConstant("v_separation", "PopupMenu", Touch.TouchMode.IsOn ? 36 : 14);

        theme.SetStylebox("panel", "TooltipPanel", Box(c.Paper, c.Ink, w, 12, 8));
        theme.SetColor("font_color", "TooltipLabel", c.Ink);
        theme.SetColor("font_shadow_color", "TooltipLabel", Colors.Transparent);
        theme.SetFontSize("font_size", "TooltipLabel", NoteText);

        theme.SetStylebox("normal", "TextEdit", Box(c.Paper, c.Ink, w, 12, 8));
        theme.SetStylebox("focus", "TextEdit", Box(Colors.Transparent, c.Accent, w + 2, 12, 8));
        theme.SetColor("font_color", "TextEdit", c.Ink);
        theme.SetColor("font_placeholder_color", "TextEdit", new Color(c.Ink, 0.55f));
        theme.SetColor("caret_color", "TextEdit", c.Ink);
        theme.SetColor("selection_color", "TextEdit", new Color(c.Accent, 0.4f));
        foreach (var name in new[] { "up_icon_modulate", "up_hover_icon_modulate", "up_pressed_icon_modulate", "down_icon_modulate", "down_hover_icon_modulate", "down_pressed_icon_modulate" })
            theme.SetColor(name, "SpinBox", c.Ink);
        foreach (var state in States) theme.SetStylebox(state, "ColorPickerButton", Box(c.Paper, c.Ink, w, 4, 4));

        // ---- What opens over a page
        theme.SetStylebox("panel", "PopupPanel", Box(c.Paper, c.Ink, w, 12, 12));
        theme.SetStylebox("panel", "AcceptDialog", Box(c.Paper, c.Ink, 0, 16, 16));
        foreach (var name in new[] { "embedded_border", "embedded_unfocused_border" })
        {
            var border = Box(c.Ink, c.Ink, w, 4, 4);
            (border.ExpandMarginTop, border.ExpandMarginBottom, border.ExpandMarginLeft, border.ExpandMarginRight) = (40, w, w, w);
            theme.SetStylebox(name, "Window", border);
        }
        theme.SetColor("title_color", "Window", c.Paper);
        theme.SetFont("title_font", "Window", Design.Bold);
        theme.SetConstant("title_height", "Window", 40);
        foreach (var type in new[] { "Tree", "ItemList" })
        {
            theme.SetStylebox("panel", type, Box(c.Paper, c.Ink, w, 8, 8));
            theme.SetColor("font_color", type, c.Ink);
            theme.SetColor("font_hovered_color", type, c.Ink);
            theme.SetColor("font_selected_color", type, c.OnAccent);
            theme.SetStylebox("selected", type, Box(c.Accent, c.Accent, 0, 4, 2));
            theme.SetStylebox("selected_focus", type, Box(c.Accent, c.Accent, 0, 4, 2));
        }

        // ---- Switches and boxes to tick
        var empty = Box(Colors.Transparent, Colors.Transparent, 0, 6, 10);
        var bare = Box(Colors.Transparent, Colors.Transparent, 0, 0, 10);
        foreach (var type in new[] { "CheckBox", "CheckButton" })
        {
            // A switch stands in a row of its own, in line with the other rows.
            var around = type == "CheckButton" ? bare : empty;
            Button(theme, type, Design.SemiBold, Text, (around, c.Ink), (around, c.Ink), (around, c.Ink), (around, faded), (around, c.Ink));
            theme.SetConstant("h_separation", type, 16);
            foreach (var name in new[] { "checkbox_checked_color", "checkbox_unchecked_color", "button_checked_color", "button_unchecked_color" })
                theme.SetColor(name, type, Colors.White);
        }
        foreach (var (suffix, alpha) in new[] { ("", 1f), ("_disabled", 0.4f) })
        {
            theme.SetIcon("checked" + suffix, "CheckBox", Tick(c, true, alpha));
            theme.SetIcon("unchecked" + suffix, "CheckBox", Tick(c, false, alpha));
            theme.SetIcon("checked" + suffix, "CheckButton", Switch(c, true, alpha));
            theme.SetIcon("unchecked" + suffix, "CheckButton", Switch(c, false, alpha));
        }

        // ---- The rest
        theme.SetStylebox("separator", "HSeparator", new StyleBoxLine { Color = c.Ink, Thickness = w });
        theme.SetStylebox("separator", "VSeparator", new StyleBoxLine { Color = c.Ink, Thickness = w, Vertical = true });
        theme.SetConstant("separation", "HSeparator", 20);
        theme.SetConstant("separation", "HBoxContainer", 12);
        theme.SetConstant("separation", "VBoxContainer", 12);

        theme.SetStylebox("background", "ProgressBar", Box(c.Paper, c.Ink, w, 0, 0));
        theme.SetStylebox("fill", "ProgressBar", Box(c.Accent, c.Ink, w, 0, 0));
        theme.SetColor("font_color", "ProgressBar", c.Ink);

        foreach (var (type, across) in new[] { ("VScrollBar", 6), ("HScrollBar", 6) })
        {
            var room = Box(Colors.Transparent, Colors.Transparent, 0, across, across);
            theme.SetStylebox("scroll", type, room);
            theme.SetStylebox("scroll_focus", type, room);
            foreach (var (state, colour) in new[] { ("grabber", c.Ink), ("grabber_highlight", c.Accent), ("grabber_pressed", c.Accent) })
                theme.SetStylebox(state, type, Box(colour, Colors.Transparent, 0, across, across));
        }
        return theme;
    }

    /// <summary>For a panel beside the world, where there are many fields in little room.</summary>
    public static Theme Compact(Design.Palette c)
    {
        var theme = new Theme { DefaultFontSize = NoteText + 1 };
        var w = c.Border;
        theme.SetStylebox("normal", "LineEdit", Box(c.Paper, c.Ink, w, 12, 8));
        theme.SetStylebox("read_only", "LineEdit", Box(c.Paper, new Color(c.Ink, 0.4f), w, 12, 8));
        theme.SetStylebox("focus", "LineEdit", Box(Colors.Transparent, c.Accent, w + 2, 12, 8));
        return theme;
    }

    private static StyleBoxFlat Box(Color fill, Color edge, int border, float across, float down)
    {
        var box = new StyleBoxFlat { BgColor = fill, BorderColor = edge };
        box.SetBorderWidthAll(border);
        (box.ContentMarginLeft, box.ContentMarginRight, box.ContentMarginTop, box.ContentMarginBottom) = (across, across, down, down);
        return box;
    }

    private static StyleBoxFlat Under(Color fill, Color edge, float across, float down)
    {
        var box = Box(fill, edge, 0, across, down);
        box.BorderWidthBottom = 2;
        return box;
    }

    /// <summary>A station sign: a full plate with a line inside its edge.</summary>
    private static StyleBox SignBox(Design.Palette c)
    {
        var fill = Colors.Black;
        var line = c.Border == 3 ? Colors.White : c.Accent;
        var image = Image.CreateEmpty(24, 24, false, Image.Format.Rgba8);
        image.Fill(fill);
        image.FillRect(new Rect2I(5, 5, 14, 14), line);
        image.FillRect(new Rect2I(8, 8, 8, 8), fill);
        var texture = new StyleBoxTexture { Texture = ImageTexture.CreateFromImage(image) };
        texture.SetTextureMarginAll(10);
        (texture.ContentMarginLeft, texture.ContentMarginRight, texture.ContentMarginTop, texture.ContentMarginBottom) = (34, 34, 20, 20);
        return texture;
    }

    private static void Button(Theme theme, string type, Font font, int size, params (StyleBox Box, Color Text)[] looks)
    {
        theme.SetFont("font", type, font);
        theme.SetFontSize("font_size", type, size);
        theme.SetStylebox("focus", type, new StyleBoxEmpty());
        for (var i = 0; i < States.Length; i++)
        {
            theme.SetStylebox(States[i], type, looks[i].Box);
            var name = States[i] == "normal" ? "" : $"{States[i]}_";
            theme.SetColor($"font_{name}color", type, looks[i].Text);
            theme.SetColor($"icon_{(States[i] == "normal" ? "normal_" : name)}color", type, looks[i].Text);
        }
        theme.SetColor("font_focus_color", type, looks[0].Text);
    }

    private static void Label(Theme theme, string type, Font font, int size, Color colour)
    {
        theme.SetTypeVariation(type, "Label");
        theme.SetFont("font", type, font);
        theme.SetFontSize("font_size", type, size);
        theme.SetColor("font_color", type, colour);
    }

    // The pictures are drawn twice as large as they are shown, so that they stay sharp on large screens.
    private static ImageTexture Picture(int width, int height, Action<Action<int, int, int, int, Color>> draw)
    {
        var image = Image.CreateEmpty(width * 2, height * 2, false, Image.Format.Rgba8);
        draw((x, y, w, h, colour) => image.FillRect(new Rect2I(x * 2, y * 2, w * 2, h * 2), colour));
        var texture = ImageTexture.CreateFromImage(image);
        texture.SetSizeOverride(new Vector2I(width, height));
        return texture;
    }

    private static ImageTexture Tick(Design.Palette c, bool on, float alpha) => Picture(34, 34, fill =>
    {
        fill(0, 0, 34, 34, new Color(c.Ink, alpha));
        fill(3, 3, 28, 28, new Color(c.Paper, 1));
        if (on) fill(8, 8, 18, 18, new Color(c.Accent, alpha));
    });

    private static ImageTexture Switch(Design.Palette c, bool on, float alpha) => Picture(72, 36, fill =>
    {
        fill(0, 0, 72, 36, new Color(c.Ink, alpha));
        fill(3, 3, 66, 30, on ? new Color(Design.Green, alpha) : c.Paper);
        fill(on ? 39 : 6, 6, 27, 24, on ? new Color(1, 1, 1, alpha) : new Color(c.Ink, alpha));
    });
}
