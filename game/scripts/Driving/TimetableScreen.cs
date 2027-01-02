using System;
using Godot;
using Weltgleis.Core.Timetables;
using Weltgleis.Game.Style;
using Weltgleis.Game.Touch;

namespace Weltgleis.Game.Driving;

/// <summary>The stops with their planned and real times. At the last stop it also says how the drive was. The time stands still meanwhile.</summary>
internal partial class TimetableScreen : ColorRect
{
    public sealed record Actions(Action Restart, Action ChangeTrain, Action Leave);

    private static readonly (string Name, int Width)[] Columns = [("Stop", 0), ("Arrive", 110), ("Arrived", 110), ("Leave", 110), ("Left", 110), ("Late", 80)];

    private readonly Journey _journey;
    private readonly Actions _actions;
    private readonly CenterContainer _centre = new();

    public TimetableScreen(Journey journey, Actions actions)
    {
        (_journey, _actions) = (journey, actions);
        (Color, Visible) = (new Color(0, 0, 0, 0.65f), false);
    }

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_centre);
        _centre.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
    }

    public void Toggle()
    {
        Visible = !Visible;
        if (Visible) Fill();
    }

    /// <summary>A time of day as it stands in a timetable.</summary>
    public static string Clock(double? time) => time is { } t ? $"{TimeSpan.FromSeconds(Math.Floor(t / 60) * 60):hh\\:mm}" : "";

    private void Fill()
    {
        foreach (var child in _centre.GetChildren())
        {
            _centre.RemoveChild(child);
            child.QueueFree();
        }
        var (calls, isFinished) = (_journey.Calls, _journey.IsFinished);
        var box = new PanelContainer { ThemeTypeVariation = DesignTheme.Framed, CustomMinimumSize = new Vector2(1100, 0) };
        _centre.AddChild(box);
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 0);
        box.AddChild(column);

        // ---- Head, with the points when the drive is over
        var head = new PanelContainer();
        head.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = Design.Colour.Strong, ContentMarginLeft = 32, ContentMarginRight = 32, ContentMarginTop = 20, ContentMarginBottom = 20 });
        var heading = new HBoxContainer();
        var words = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        words.AddThemeConstantOverride("separation", 0);
        words.AddChild(OnHead(isFinished ? "Arrived" : "Timetable", DesignTheme.Title));
        var route = OnHead($"{calls[0].Plan.Name} – {calls[^1].Plan.Name}");
        (route.ClipText, route.TextOverrunBehavior) = (true, TextServer.OverrunBehavior.TrimEllipsis);
        words.AddChild(route);
        heading.AddChild(words);
        if (isFinished)
        {
            heading.AddChild(OnHead($"{_journey.Points}", DesignTheme.Title));
            heading.AddChild(OnHead($"of {Journey.FullPoints} points"));
        }
        head.AddChild(heading);
        column.AddChild(head);

        var margin = new MarginContainer();
        foreach (var side in new[] { "left", "right", "top", "bottom" }) margin.AddThemeConstantOverride($"margin_{side}", 28);
        column.AddChild(margin);
        var inner = new VBoxContainer();
        inner.AddThemeConstantOverride("separation", 20);
        margin.AddChild(inner);

        // ---- The stops, and what went wrong. Long lists scroll.
        var list = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        list.AddThemeConstantOverride("separation", 0);
        list.AddChild(Row(Columns.Length, i => (Columns[i].Name, null), DesignTheme.Note));
        foreach (var call in calls)
        {
            list.AddChild(Rule());
            var late = call.Delay is { } delay ? Journey.Minutes(delay) : 0;
            list.AddChild(Row(Columns.Length, i => i switch
            {
                0 => (call.Plan.Name, null),
                1 => (Clock(call.Plan.Arrival), null),
                2 => call.IsSkipped ? ("missed", Design.Red) : (call.Plan.Arrival is null ? "" : Clock(call.Arrival), null),
                3 => (Clock(call.Plan.Departure), null),
                4 => (Clock(call.Departure), null),
                _ => (late > 0 ? $"+{late}" : "", Design.Red),
            }, !isFinished && call == (_journey.Here ?? _journey.Next) ? DesignTheme.Strong : ""));
        }
        list.AddChild(Rule());
        var faults = _journey.Faults();
        if (isFinished && faults.Count == 0) list.AddChild(new Label { Text = "On time at every stop, and no mistakes." });
        foreach (var fault in faults)
        {
            var line = new HBoxContainer();
            line.AddChild(new Label { Text = fault.Text, SizeFlagsHorizontal = SizeFlags.ExpandFill, ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis });
            line.AddChild(new Label { Text = $"−{fault.Points}", ThemeTypeVariation = DesignTheme.Strong });
            list.AddChild(line);
        }
        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, ScrollDeadzone = TouchMode.IsOn ? 12 : 0 };
        scroll.AddChild(list);
        inner.AddChild(scroll);
        // Only now it has its letters, and so its size.
        scroll.CustomMinimumSize = new Vector2(0, Math.Min(list.GetCombinedMinimumSize().Y + 8, 560));

        // ---- What to do next
        var buttons = new HBoxContainer();
        buttons.AddThemeConstantOverride("separation", 16);
        inner.AddChild(buttons);
        void Add(string glyph, string text, Action action, string look = "")
        {
            var button = new IconButton(glyph, text) { ThemeTypeVariation = look, SizeFlagsHorizontal = SizeFlags.ExpandFill };
            button.Pressed += action;
            buttons.AddChild(button);
        }
        Add(Glyph.Play, "Continue", Toggle, DesignTheme.Primary);
        if (!isFinished) return;
        Add(Glyph.Again, "Drive again", _actions.Restart);
        Add(Glyph.Train, "Other train", _actions.ChangeTrain);
        Add(Glyph.Home, "Main menu", _actions.Leave);
    }

    private static Label OnHead(string text, string look = "")
    {
        var label = new Label { Text = text, ThemeTypeVariation = look, SizeFlagsVertical = SizeFlags.ShrinkCenter };
        label.AddThemeColorOverride("font_color", Design.Colour.OnStrong);
        return label;
    }

    private static HBoxContainer Row(int count, Func<int, (string Text, Color? Colour)> cell, string look)
    {
        var row = new HBoxContainer();
        for (var i = 0; i < count; i++)
        {
            var (text, colour) = cell(i);
            var label = new Label { Text = text, ThemeTypeVariation = look, CustomMinimumSize = new Vector2(Columns[i].Width, 0), HorizontalAlignment = i == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right };
            if (i == 0) (label.SizeFlagsHorizontal, label.ClipText, label.TextOverrunBehavior) = (SizeFlags.ExpandFill, true, TextServer.OverrunBehavior.TrimEllipsis);
            if (colour is { } c) label.AddThemeColorOverride("font_color", c);
            row.AddChild(label);
        }
        return row;
    }

    private static HSeparator Rule()
    {
        var rule = new HSeparator();
        rule.AddThemeConstantOverride("separation", 14);
        return rule;
    }
}
