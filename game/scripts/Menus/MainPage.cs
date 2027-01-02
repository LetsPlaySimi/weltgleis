using System;
using Godot;
using Weltgleis.Game.Style;
using Weltgleis.Game.Touch;

namespace Weltgleis.Game;

/// <summary>The main menu: the logo, the settings and six ways to go, on the picture of five trains.</summary>
public partial class MainPage(Library library, MainPage.Actions actions, string message) : Control
{
    public sealed record Actions(Action Play, Action<Library.Entry> Continue, Action Fleet, Action TrainDownloads, Action RouteDownloads,
        Action RouteCreator, Action SceneryEditor, Action Settings);

    private Button? _continue;
    private Tile _play = null!;
    private Library.Entry? _last;
    private readonly PanelContainer _news = new() { SizeFlagsHorizontal = SizeFlags.ShrinkBegin, Visible = false };
    private readonly Label _newsText = NoteText();

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        var margin = new MarginContainer { MouseFilter = MouseFilterEnum.Ignore };
        var safe = TouchMode.Margins(GetWindow());
        foreach (var (side, room) in new[] { ("left", 80 + safe.Left), ("right", 80 + safe.Right), ("top", 52 + safe.Top), ("bottom", 64 + safe.Bottom) })
            margin.AddThemeConstantOverride($"margin_{side}", (int)room);
        AddChild(margin);
        margin.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var all = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        all.AddThemeConstantOverride("separation", 20);
        margin.AddChild(all);

        var top = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        all.AddChild(top);
        var logo = Backdrop.Logo(136);
        logo.SizeFlagsVertical = SizeFlags.ShrinkBegin;
        top.AddChild(logo);
        top.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore });
        var corner = new HBoxContainer { SizeFlagsVertical = SizeFlags.ShrinkBegin };
        corner.AddThemeConstantOverride("separation", 16);
        top.AddChild(corner);
        var settings = new IconButton(Glyph.Gear, "Settings") { CustomMinimumSize = new Vector2(0, 72) };
        settings.Pressed += actions.Settings;
        corner.AddChild(settings);
        if (!TouchMode.IsTablet)
        {
            var quit = new IconButton(Glyph.Power) { TooltipText = "Quit", Name = "Quit" };
            quit.Pressed += () => GetTree().Quit();
            corner.AddChild(quit);
        }

        all.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore });
        if (message.Length > 0)
        {
            var note = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ShrinkBegin };
            var text = NoteText();
            text.Text = message;
            note.AddChild(text);
            all.AddChild(note);
        }
        _news.AddChild(_newsText);
        all.AddChild(_news);

        var tiles = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        tiles.AddThemeConstantOverride("separation", 20);
        all.AddChild(tiles);
        Tile Add(string glyph, string title, string about, Action action, bool primary = false)
        {
            var tile = new Tile(glyph, title, about, primary);
            tile.Pressed += action;
            tiles.AddChild(tile);
            return tile;
        }
        _play = Add(Glyph.Play, "Play", "", actions.Play, primary: true);
        Add(Glyph.Depot, "My Fleet", "Your vehicles", actions.Fleet);
        Add(Glyph.Train, "Train Downloads", "New trains and liveries", actions.TrainDownloads);
        Add(Glyph.Download, "Route Downloads", "Railway lines and scenery from others", actions.RouteDownloads);
        Add(Glyph.Route, "Route Creator", "Make your own route from the map", actions.RouteCreator);
        // The editor needs a mouse and a keyboard.
        if (!TouchMode.IsOn) Add(Glyph.Tree, "Scenery Editor", "Build stations, no train needed", actions.SceneryEditor);
    }

    private static Label NoteText() => new() { AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(900, 0) };

    /// <summary>Tells about the update of the vehicles, as long as there is something to tell.</summary>
    public override void _Process(double delta)
    {
        if (library.TrainUpdate is not { } update) return;
        var progress = update.Progress;
        var ended = !update.IsRunning;
        _newsText.Text = ended ? update.Outcome
            : progress.Received > 0 ? $"Bringing your vehicles up to date: {progress.Stage}, {progress.Received / 1e6:0} MB so far" : "";
        _news.Visible = _newsText.Text.Length > 0;
        if (ended) library.TrainUpdate = null;
    }

    /// <summary>Called whenever the menu appears: the route of the last drive may be another one, or gone.</summary>
    public void Open()
    {
        _last = null;
        if (library.TrainUpdate is null) _news.Visible = false;
        foreach (var route in library.List())
            if (route.Id == Design.Settings.LastRoute) _last = route;
        _continue?.QueueFree();
        _continue = null;
        if (_last is not { } last) return;
        var stops = last.Name.Split(" – ");
        var button = new Button
        {
            Text = $"Continue: {(stops.Length > 1 ? $"{stops[0]} – {stops[^1]}" : last.Name)}",
            ThemeTypeVariation = DesignTheme.OnAccent,
            FocusMode = FocusModeEnum.None,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            Alignment = HorizontalAlignment.Left,
        };
        button.Pressed += () => actions.Continue(last);
        _play.AddChild(button);
        button.SetAnchorsAndOffsetsPreset(LayoutPreset.BottomWide);
        (button.OffsetLeft, button.OffsetRight, button.OffsetTop, button.OffsetBottom) = (12, -12, -76, -14);
        _continue = button;
    }
}
