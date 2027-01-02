using System;
using Godot;
using Weltgleis.Core.Protection;
using Weltgleis.Game.Style;
using Weltgleis.Game.Touch;

namespace Weltgleis.Game.Driving;

/// <summary>Escape stops the time and offers what to do next. Beside it is how to drive.</summary>
internal partial class PauseScreen : ColorRect
{
    public sealed record Actions(Action Restart, Action ChangeTrain, Action? Timetable, Action Edit, Action Leave);

    private readonly string _route;
    private readonly ITrainProtection _protection;
    private readonly Actions _actions;
    private readonly Label _address = new() { HorizontalAlignment = HorizontalAlignment.Right, SizeFlagsHorizontal = SizeFlags.ExpandFill, ThemeTypeVariation = DesignTheme.Strong };

    public PauseScreen(string route, ITrainProtection protection, Actions actions)
    {
        (_route, _protection, _actions) = (route, protection, actions);
        (Color, Visible) = (new Color(0, 0, 0, 0.65f), false);
    }

    public string Address { set => _address.Text = value; }

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var centre = new CenterContainer();
        AddChild(centre);
        centre.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 24);
        centre.AddChild(row);

        // ---- What to do next
        var box = new PanelContainer { ThemeTypeVariation = DesignTheme.Framed, SizeFlagsVertical = SizeFlags.ShrinkBegin, CustomMinimumSize = new Vector2(520, 0) };
        row.AddChild(box);
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 0);
        box.AddChild(column);
        var head = new PanelContainer();
        head.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = Design.Colour.Strong, ContentMarginLeft = 32, ContentMarginRight = 32, ContentMarginTop = 24, ContentMarginBottom = 24 });
        var heading = new VBoxContainer();
        heading.AddThemeConstantOverride("separation", 0);
        foreach (var label in new[]
                 {
                     new Label { Text = "Paused", ThemeTypeVariation = DesignTheme.Title },
                     new Label { Text = _route, AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(100, 0) },
                 })
        {
            label.AddThemeColorOverride("font_color", Design.Colour.OnStrong);
            heading.AddChild(label);
        }
        head.AddChild(heading);
        column.AddChild(head);
        var margin = new MarginContainer();
        foreach (var side in new[] { "left", "right", "top", "bottom" }) margin.AddThemeConstantOverride($"margin_{side}", 28);
        column.AddChild(margin);
        var buttons = new VBoxContainer();
        margin.AddChild(buttons);

        var carryOn = new IconButton(Glyph.Play, "Continue", 28) { ThemeTypeVariation = DesignTheme.Primary, CustomMinimumSize = new Vector2(0, 88) };
        carryOn.Pressed += () => Visible = false;
        buttons.AddChild(carryOn);
        void Add(string glyph, string text, Action action, string look = "")
        {
            var button = new IconButton(glyph, text) { ThemeTypeVariation = look };
            button.Pressed += action;
            buttons.AddChild(button);
        }
        if (_actions.Timetable is { } timetable) Add(Glyph.List, "Timetable", timetable);
        Add(Glyph.Again, "Start again", _actions.Restart);
        Add(Glyph.Train, "Change the train", _actions.ChangeTrain);
        // The editor needs a mouse and a keyboard.
        if (!TouchMode.IsOn) Add(Glyph.Pen, "Edit the surroundings", _actions.Edit);
        buttons.AddChild(new Control { CustomMinimumSize = new Vector2(0, 8) });
        Add(Glyph.Home, "Main menu", _actions.Leave);
        // On a tablet the system ends the game.
        if (!TouchMode.IsTablet) Add(Glyph.Power, "Quit", () => GetTree().Quit(), DesignTheme.Quiet);

        // ---- How to drive
        var help = new PanelContainer { ThemeTypeVariation = DesignTheme.Card, SizeFlagsVertical = SizeFlags.ShrinkBegin, CustomMinimumSize = new Vector2(860, 0) };
        row.AddChild(help);
        var list = KeyList.Make(_protection);
        help.AddChild(list);
        var rule = new HSeparator();
        rule.AddThemeConstantOverride("separation", 24);
        list.AddChild(rule);
        var remote = new HBoxContainer();
        var phone = new Label { Text = Glyph.Phone };
        phone.AddThemeFontOverride("font", Design.Icons);
        remote.AddChild(phone);
        remote.AddChild(new Label { Text = "Remote cab" });
        remote.AddChild(_address);
        list.AddChild(remote);
    }
}
