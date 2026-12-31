using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Weltgleis.Core.Network;
using Weltgleis.Game.Style;
using Weltgleis.Geo;

namespace Weltgleis.Game;

/// <summary>The first step of "Play": which route. The chosen one is on the map.</summary>
public partial class RoutesPage(Library library, Action back, Action<string, string> drive, Action downloads, Action creator)
    : Page(library, "Play: choose a route", back)
{
    /// <summary>What the list and the map show of a route.</summary>
    private sealed record Shape(string[] Stops, (string Name, GeoPoint At)[] Marks, GeoPoint[] Way);

    private const double Step = 40; // m between two points of the course on the map

    // By the id of the route. Reading a route takes a moment.
    private static readonly Dictionary<string, Shape> Shapes = [];

    private VBoxContainer _list = null!;
    private HBoxContainer _actions = null!;
    private Button _delete = null!, _go = null!;
    private Library.Entry? _chosen;
    private int _visit;

    protected override float ColumnWidth => 700;
    protected override int ColumnPadding => 0;

    protected override void Fill()
    {
        _list = AddList();
        var frame = Map.GetParent<Control>();
        Body.RemoveChild(frame);
        var side = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        side.AddThemeConstantOverride("separation", 20);
        frame.SizeFlagsVertical = SizeFlags.ExpandFill;
        side.AddChild(frame);
        _actions = new HBoxContainer { CustomMinimumSize = new Vector2(0, 92) };
        _actions.AddThemeConstantOverride("separation", 20);
        side.AddChild(_actions);
        Body.AddChild(side);
        Map.Style = section => new RailMap.Look(new Color(Style.Design.Colour.Ink, 0.35f), 2);
    }

    public override void Open()
    {
        var visit = ++_visit;
        var routes = Library.List();
        _chosen = routes.FirstOrDefault(r => r.Id == (_chosen?.Id ?? Design.Settings.LastRoute)) ?? routes.FirstOrDefault();
        List(routes);

        var network = Library.Sections.Network();
        Map.Show(network);
        if (_chosen is null) Map.LookAt(network.Sections.SelectMany(s => s.Points));
        ShowChosen();

        foreach (var route in routes.OrderBy(r => r.Id == _chosen?.Id ? 0 : 1).Where(r => !Shapes.ContainsKey(r.Id))) Read(route.Id, visit);
    }

    private void ShowChosen()
    {
        var shape = _chosen is null ? null : Shapes.GetValueOrDefault(_chosen.Id);
        Map.Way = shape?.Way ?? [];
        Map.Signs = shape?.Marks ?? [];
        if (shape is { Way.Length: > 1 }) Map.LookAt(shape.Way);
        else if (_chosen is not null) Map.LookAt(Library.Routes.List().Where(r => r.Id == _chosen.Id).SelectMany(r => new[] { r.From, r.To }));
        Map.QueueRedraw();
    }

    private async void Read(string id, int visit)
    {
        try
        {
            var shape = await Task.Run(() => ShapeOf(Library.LoadNetwork(id)));
            Shapes[id] = shape;
            if (!IsInstanceValid(this) || visit != _visit) return;
            List(Library.List());
            if (id == _chosen?.Id) ShowChosen();
        }
        catch (Exception e)
        {
            // Only the stations in the list are missing. What is wrong with the route is said when it is opened.
            GD.PushWarning($"{id}: {e.Message}");
        }
    }

    private static Shape ShapeOf(NetworkData network)
    {
        GeoPoint Geo(double x, double z) => Weltgleis.Geo.Projection.ToGeo(network.OriginLatitude, network.OriginLongitude, new Point(x, z));
        var stops = network.Stops.ToArray();
        var marks = stops.Select(name => network.Stations.FirstOrDefault(s => s.Name == name)).OfType<StationData>()
            .Select(s => (s.Name, Geo(s.X, s.Z))).ToArray();
        var way = new List<GeoPoint>();
        try
        {
            var line = RouteLine.Between(new TrackGraph(network));
            for (var at = line.Origin; at < line.Destination; at += Step)
            {
                var pose = line.PoseAt(at);
                way.Add(Geo(pose.X, pose.Z));
            }
        }
        catch (InvalidOperationException e)
        {
            // Only the course on the map is missing then.
            GD.PushWarning(e.Message);
        }
        return new Shape(stops, marks, [.. way]);
    }

    private void List(IReadOnlyList<Library.Entry> routes)
    {
        Clear(_list);
        foreach (var route in routes) _list.AddChild(Line(route));
        if (routes.Count == 0)
        {
            _list.AddChild(Text("There are no routes here yet. Under \"Route Downloads\" choose the part of the railway that you want to drive on. "
                + "The \"Route Creator\" then makes a route from it."));
            _list.AddChild(Button(Glyph.Download, "Route Downloads", downloads));
            _list.AddChild(Button(Glyph.Route, "Route Creator", creator));
        }

        Clear(_actions);
        if (_chosen is not { } chosen) return;
        var delete = DeleteButton("Delete route", () =>
        {
            Library.Routes.Delete(chosen.Id);
            _chosen = null;
            Open();
        });
        delete.CustomMinimumSize = new Vector2(300, 0);
        _actions.AddChild(delete);
        var go = Button(Glyph.Forward, "Choose your train", () => drive(chosen.Id, chosen.Name), DesignTheme.Primary);
        go.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _actions.AddChild(go);
    }

    /// <summary>A route as in a timetable: its name, how long it is, and its stations on a line.</summary>
    private Button Line(Library.Entry route)
    {
        var button = new RouteRow(route, Shapes.GetValueOrDefault(route.Id)?.Stops, route.Id == _chosen?.Id);
        button.Pressed += () =>
        {
            _chosen = route;
            List(Library.List());
            ShowChosen();
        };
        return button;
    }
}

/// <summary>A route in the list. Its text is for <see cref="Touch.TouchTest"/>, and for readers of the screen.</summary>
public partial class RouteRow : Button
{
    private readonly bool _chosen;
    private readonly MarginContainer _inside = new() { MouseFilter = MouseFilterEnum.Ignore };

    public RouteRow(Library.Entry route, string[]? stops, bool chosen)
    {
        (_chosen, FocusMode, ThemeTypeVariation, ClipText) = (chosen, FocusModeEnum.None, DesignTheme.Row, true);
        Text = $"{route.Name}, {route.Details}";
        foreach (var colour in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_hover_pressed_color", "font_disabled_color" })
            AddThemeColorOverride(colour, Colors.Transparent);
        _inside.AddThemeConstantOverride("margin_left", 30);
        _inside.AddThemeConstantOverride("margin_right", 26);
        _inside.AddThemeConstantOverride("margin_top", 18);
        _inside.AddThemeConstantOverride("margin_bottom", 16);
        var column = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        column.AddThemeConstantOverride("separation", 10);
        _inside.AddChild(column);
        var head = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        head.AddChild(new Label
        {
            Text = route.Name,
            ThemeTypeVariation = DesignTheme.Strong,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(100, 0),
        });
        var length = new Label { Text = route.Details, ThemeTypeVariation = DesignTheme.Heading, SizeFlagsVertical = SizeFlags.ShrinkBegin };
        length.AddThemeFontOverride("font", Design.CondensedBold);
        head.AddChild(length);
        column.AddChild(head);
        if (stops is { Length: > 1 }) column.AddChild(new WayLine(stops));
        AddChild(_inside);
        _inside.MinimumSizeChanged += Fit;
    }

    public override void _Ready() => Fit();

    public override void _Notification(int what)
    {
        if (what == NotificationResized) _inside.Size = Size;
    }

    private void Fit() => CustomMinimumSize = new Vector2(0, _inside.GetCombinedMinimumSize().Y);

    public override void _Draw()
    {
        if (_chosen) DrawRect(new Rect2(0, 0, 12, Size.Y - 2), Design.Colour.Accent);
    }
}
