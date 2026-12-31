using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Weltgleis.Core.Network;
using Weltgleis.Game.Style;

namespace Weltgleis.Game;

/// <summary>Where to build: a route and a station on it. No train is needed.</summary>
public partial class SceneryEditorPage(Library library, Action back, Action<string, string, double> edit)
    : Page(library, "Scenery Editor", back, PageLayout.Free)
{
    private VBoxContainer _routes = null!, _places = null!;
    private Label _name = null!;
    private Button _build = null!;
    private Library.Entry? _route;
    private (string Name, double Distance)? _place;
    private IReadOnlyList<(string Name, double Distance)> _stations = [];
    private int _visit;

    protected override void Fill()
    {
        _routes = Titled("1. Route", 520);
        _places = Titled("2. Place", 620);
        Body.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore });
        var side = new VBoxContainer { SizeFlagsVertical = SizeFlags.ShrinkEnd };
        Body.AddChild(side);
        var card = AddBox(570, 36, side);
        card.AddThemeConstantOverride("separation", 16);
        card.AddChild(_name = new Label { ThemeTypeVariation = DesignTheme.Heading, AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(100, 0) });
        card.AddChild(Text("You fly over the station with a free camera and build platforms, trees, houses and the ground. No train is needed. "
            + "What you have built is shared under \"Route Downloads\", \"Scenery\"."));
        _build = Button(Glyph.Tools, "Build here", () => edit(_route!.Id, _route.Name, _place!.Value.Distance), DesignTheme.Primary);
        _build.CustomMinimumSize = new Vector2(0, 92);
        card.AddChild(_build);
    }

    /// <summary>A box with a head over a list.</summary>
    private VBoxContainer Titled(string title, float width)
    {
        var column = AddBox(width, 0);
        column.AddThemeConstantOverride("separation", 0);
        var head = new PanelContainer { ThemeTypeVariation = DesignTheme.Head, CustomMinimumSize = new Vector2(0, 80) };
        head.AddChild(new Label { Text = title, ThemeTypeVariation = DesignTheme.Heading, VerticalAlignment = VerticalAlignment.Center });
        column.AddChild(head);
        return AddList(column);
    }

    public override void Open()
    {
        var routes = Library.List();
        Choose(routes.FirstOrDefault(r => r.Id == (_route?.Id ?? Design.Settings.LastRoute)) ?? routes.FirstOrDefault(), routes);
    }

    private async void Choose(Library.Entry? route, IReadOnlyList<Library.Entry> routes)
    {
        var visit = ++_visit;
        (_route, _place, _stations) = (route, null, []);
        Clear(_routes);
        foreach (var entry in routes)
        {
            var button = new ChoiceRow(entry.Name, entry == route);
            button.Pressed += () => Choose(entry, routes);
            _routes.AddChild(button);
        }
        ShowPlaces(route is null ? "There are no routes here yet." : "Reading the route ...");
        if (route is null) return;
        try
        {
            var stations = await Task.Run(() => RouteLine.Between(new TrackGraph(Library.LoadNetwork(route.Id))).Stations);
            if (!IsInstanceValid(this) || visit != _visit) return;
            (_stations, _place) = (stations, stations.Count > 0 ? stations[0] : null);
            ShowPlaces("No station on this route.");
        }
        catch (Exception e)
        {
            GD.PushWarning($"{route.Name}: {e.Message}");
            if (IsInstanceValid(this) && visit == _visit) ShowPlaces($"{route.Name} cannot be opened: {e.Message}");
        }
    }

    private void ShowPlaces(string instead)
    {
        Clear(_places);
        for (var i = 0; i < _stations.Count; i++)
        {
            var station = _stations[i];
            var button = new StationRow(station.Name, station == _place, first: i == 0, last: i == _stations.Count - 1);
            button.Pressed += () =>
            {
                _place = station;
                ShowPlaces(instead);
            };
            _places.AddChild(button);
        }
        if (_stations.Count == 0) _places.AddChild(Text(instead));
        _name.Text = _place?.Name ?? "Choose a place";
        _build.Disabled = _place is null;
    }
}

/// <summary>A line of a list of which one is chosen.</summary>
public partial class ChoiceRow : Button
{
    private readonly bool _chosen;

    public ChoiceRow(string text, bool chosen)
    {
        (_chosen, FocusMode, ThemeTypeVariation) = (chosen, FocusModeEnum.None, DesignTheme.Row);
        (Text, Alignment, AutowrapMode, CustomMinimumSize) = (text, HorizontalAlignment.Left, TextServer.AutowrapMode.WordSmart, new Vector2(0, 80));
    }

    public override void _Draw()
    {
        if (_chosen) DrawRect(new Rect2(0, 0, 12, Size.Y - 2), Design.Colour.Accent);
    }
}

/// <summary>A station on a line that runs down the list.</summary>
public partial class StationRow : Button
{
    private const float Line = 10, At = 46;
    private readonly bool _chosen, _first, _last;

    public StationRow(string name, bool chosen, bool first, bool last)
    {
        (_chosen, _first, _last, FocusMode) = (chosen, first, last, FocusModeEnum.None);
        (Text, CustomMinimumSize) = (name, new Vector2(0, 78));
        // Drawn here, so that the mark of the chosen one covers the whole row.
        foreach (var colour in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_hover_pressed_color" }) AddThemeColorOverride(colour, Colors.Transparent);
        foreach (var box in new[] { "normal", "hover", "pressed", "hover_pressed" }) AddThemeStyleboxOverride(box, new StyleBoxEmpty());
        ClipText = true;
    }

    public override void _Draw()
    {
        var paint = _chosen ? Design.Colour.OnAccent : Design.Colour.Ink;
        if (_chosen) DrawRect(new Rect2(Vector2.Zero, Size), Design.Colour.Accent);
        else if (IsHovered()) DrawRect(new Rect2(Vector2.Zero, Size), Design.Colour.Ink with { A = 0.08f });
        var middle = Size.Y / 2;
        DrawRect(new Rect2(At - Line / 2, _first ? middle : 0, Line, _first ? Size.Y - middle : _last ? middle : Size.Y), paint);
        var tick = _chosen ? new Vector2(40, 30) : new Vector2(40, _first || _last ? 14 : 12);
        DrawRect(new Rect2(At - tick.X / 2, middle - tick.Y / 2, tick.X, tick.Y), paint);
        var font = Design.SemiBold;
        DrawString(font, new Vector2(92, middle + font.GetAscent(DesignTheme.ButtonText) / 2 - 2), Text, width: Size.X - 100, fontSize: DesignTheme.ButtonText, modulate: paint);
    }
}
