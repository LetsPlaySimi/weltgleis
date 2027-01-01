using Godot;
using Weltgleis.Game.Style;

namespace Weltgleis.Game;

/// <summary>The picture behind the menu, five trains that come towards the player. Behind a page there is a veil over it.</summary>
public partial class Backdrop : Control
{
    private readonly ColorRect _veil = new();

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var picture = new TextureRect
        {
            Texture = GD.Load<Texture2D>("res://assets/menu/background.jpg"),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
            TextureFilter = TextureFilterEnum.LinearWithMipmaps,
        };
        AddChild(picture);
        picture.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_veil);
        _veil.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
    }

    /// <summary>Behind a page the picture steps back. In the main menu all text has a box of its own, and nothing dulls the picture.</summary>
    public void Dim(bool page)
    {
        var dark = Design.Colour.Paper == Colors.Black;
        _veil.Visible = page;
        _veil.Color = dark ? new Color(0, 0, 0, 0.6f) : new Color(1, 1, 1, 0.42f);
    }

    /// <summary>The logo of the project in a box.</summary>
    public static PanelContainer Logo(float height)
    {
        var box = new PanelContainer { ThemeTypeVariation = DesignTheme.Framed };
        var margin = new MarginContainer();
        foreach (var side in new[] { "left", "right" }) margin.AddThemeConstantOverride($"margin_{side}", (int)(height / 4));
        foreach (var side in new[] { "top", "bottom" }) margin.AddThemeConstantOverride($"margin_{side}", (int)(height / 8));
        box.AddChild(margin);
        var picture = GD.Load<Texture2D>("res://assets/menu/logo.png");
        margin.AddChild(new TextureRect
        {
            Texture = picture,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            CustomMinimumSize = new Vector2(height * picture.GetWidth() / picture.GetHeight(), height),
            TextureFilter = TextureFilterEnum.LinearWithMipmaps,
        });
        return box;
    }
}
