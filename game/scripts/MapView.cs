using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Weltgleis.Core.Network;
using Weltgleis.Core.Signalling;
using Weltgleis.Core.Simulation;
using Weltgleis.Core.Variables;
using Weltgleis.Game.Style;
using Weltgleis.Game.Touch;

namespace Weltgleis.Game;

/// <summary>Plan of the network, north up. A left click on a track makes it the destination.</summary>
public partial class MapView : Control
{
    private readonly RouteLine _line;
    private readonly TrainSimulation _train;
    private readonly VariableRegistry _registry;
    private readonly Interlocking _signals;
    private float _zoom; // pixels per metre
    private Vector2 _centre;
    private readonly Label _message = new()
    {
        Text = TouchMode.IsOn ? "Tap a track to set the destination. One finger moves the map, two zoom."
            : "Click a track to set the destination. Wheel zooms, right button moves, M closes.",
        VerticalAlignment = VerticalAlignment.Center,
    };
    private StationData[] _stations = [];
    private readonly Fingers _fingers = new();
    private readonly Gesture _gesture;

    public MapView(RouteLine line, TrainSimulation train, VariableRegistry registry, Interlocking signals)
    {
        (_line, _train, _registry, _signals) = (line, train, registry, signals);
        Visible = false;
        MouseFilter = MouseFilterEnum.Stop;
        ClipContents = true;
        _gesture = new Gesture(way => _centre -= way / _zoom, ZoomAt, Choose);
    }

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        if (TouchMode.IsOn) AddChild(_fingers);
        var safe = TouchMode.IsOn ? TouchMode.Margins(GetWindow()) : default;
        var edge = 28 + (int)Mathf.Max(safe.Top, safe.Right);

        var title = new PanelContainer { ThemeTypeVariation = DesignTheme.Marked };
        var words = new VBoxContainer();
        words.AddThemeConstantOverride("separation", 0);
        words.AddChild(new Label { Text = "Map", ThemeTypeVariation = DesignTheme.Heading });
        words.AddChild(new Label { Text = _line.Graph.Data.Name, ThemeTypeVariation = DesignTheme.Note });
        title.AddChild(words);
        AddChild(title);
        title.SetAnchorsAndOffsetsPreset(LayoutPreset.TopLeft, LayoutPresetMode.Minsize, edge);

        var tools = new HBoxContainer { GrowHorizontal = GrowDirection.Begin };
        Tool(tools, new IconButton(Glyph.Plus), () => ZoomAt(1.25f, Size / 2));
        Tool(tools, new IconButton(Glyph.Minus), () => ZoomAt(0.8f, Size / 2));
        Tool(tools, new IconButton(Glyph.Target), () => _centre = TrainPlace());
        Tool(tools, new IconButton(Glyph.Cross, "Close") { ThemeTypeVariation = DesignTheme.Primary }, Toggle);
        AddChild(tools);
        tools.SetAnchorsAndOffsetsPreset(LayoutPreset.TopRight, LayoutPresetMode.Minsize, edge);

        var legend = new PanelContainer { GrowVertical = GrowDirection.Begin };
        var keys = new HBoxContainer();
        keys.AddThemeConstantOverride("separation", 14);
        foreach (var (colour, width, what) in new[] { (Design.Colour.Accent, 46, "your way"), (Design.Green, 20, "proceed"), (Design.Amber, 20, "slow"), (Design.Red, 20, "stop") })
        {
            keys.AddChild(new ColorRect { Color = colour, CustomMinimumSize = new Vector2(width, width > 20 ? 12 : 20), SizeFlagsVertical = SizeFlags.ShrinkCenter });
            keys.AddChild(new Label { Text = what, VerticalAlignment = VerticalAlignment.Center });
        }
        keys.AddChild(new VSeparator());
        keys.AddChild(_message);
        legend.AddChild(keys);
        AddChild(legend);
        legend.SetAnchorsAndOffsetsPreset(LayoutPreset.BottomLeft, LayoutPresetMode.Minsize, edge);

        var source = new Label { Text = _line.Graph.Data.Attribution, ThemeTypeVariation = DesignTheme.Note, GrowHorizontal = GrowDirection.Begin, GrowVertical = GrowDirection.Begin };
        source.AddThemeFontSizeOverride("font_size", 14);
        AddChild(source);
        source.SetAnchorsAndOffsetsPreset(LayoutPreset.BottomRight, LayoutPresetMode.Minsize, 6);

        // Those on the way first: they get their names when there is no room for all.
        var graph = _line.Graph;
        var way = _line.Points.Where((_, i) => i % 8 == 0).Select(i => graph[i]).ToList();
        _stations = graph.Data.Stations.DistinctBy(s => s.Name)
            .OrderBy(s => way.Count == 0 ? 0 : way.Min(p => (p.X - s.X) * (p.X - s.X) + (p.Z - s.Z) * (p.Z - s.Z))).ToArray();
    }

    private static void Tool(Container into, IconButton button, Action pressed)
    {
        button.CustomMinimumSize = new Vector2(72, 72);
        button.Pressed += pressed;
        into.AddChild(button);
    }

    private Vector2 TrainPlace()
    {
        var front = _line.PoseAt(_train.Position);
        return new Vector2((float)front.X, (float)front.Z);
    }

    /// <summary>What is at this place on the screen stays there.</summary>
    private void ZoomAt(float factor, Vector2 at)
    {
        _centre += (at - Size / 2) / _zoom * (1 - 1 / factor);
        _zoom *= factor;
    }

    public void Toggle()
    {
        Visible = !Visible;
        if (!Visible || _zoom > 0) return;
        var graph = _line.Graph;
        var points = Enumerable.Range(0, graph.Count).Select(i => new Vector2((float)graph[i].X, (float)graph[i].Z)).ToList();
        var box = points.Aggregate(new Rect2(points[0], Vector2.Zero), (r, p) => r.Expand(p));
        _centre = box.GetCenter();
        _zoom = 0.85f * Mathf.Min(Size.X / box.Size.X, Size.Y / box.Size.Y);
    }

    public override void _Process(double delta)
    {
        if (Visible) QueueRedraw();
    }

    private Vector2 ToScreen(Point p) => Size / 2 + (new Vector2((float)p.X, (float)p.Z) - _centre) * _zoom;

    public override void _Draw()
    {
        var graph = _line.Graph;
        var (paper, ink, accent) = (Design.Colour.Paper, Design.Colour.Ink, Design.Colour.Accent);
        DrawRect(new Rect2(Vector2.Zero, Size), paper);
        var service = new Color(ink, 0.45f);
        for (var a = 0; a < graph.Count; a++)
            foreach (var b in graph.Neighbours(a))
                if (a < b)
                    DrawLine(ToScreen(graph[a]), ToScreen(graph[b]), graph.Way(a, b).Service ? service : ink, graph.Way(a, b).Service ? 1.5f : 2.5f, true);

        var way = _line.Points.Select(i => ToScreen(graph[i])).ToArray();
        if (way.Length > 1)
        {
            DrawPolyline(way, ink, 11, true);
            DrawPolyline(way, accent, 7, true);
        }

        foreach (var signal in _signals.Signals)
            if (signal.IsMain && signal.RouteDistance is not null)
            {
                var at = ToScreen(signal.At) + new Vector2(14, -14);
                DrawCircle(at, 10, ink, antialiased: true);
                DrawCircle(at, 7, signal.State switch
                {
                    Indication.Proceed => Design.Green,
                    Indication.Slow => Design.Amber,
                    _ => Design.Red,
                }, antialiased: true);
            }

        var train = Size / 2 + (TrainPlace() - _centre) * _zoom;
        var destination = ToScreen(graph[_line.DestinationPoint]);
        var taken = new List<Rect2> { Around(train, 64), Around(destination, 56) };
        foreach (var station in _stations) Sign(station, taken);

        Mark(destination, 48, accent, Glyph.Flag, Design.Colour.OnAccent);
        Mark(train, 56, ink, Glyph.Train, paper);
    }

    private static Rect2 Around(Vector2 at, float side) => new(at - new Vector2(side, side) / 2, new Vector2(side, side));

    private void Mark(Vector2 at, float side, Color fill, string glyph, Color colour)
    {
        DrawRect(Around(at, side + 8), Design.Colour.Paper);
        DrawRect(Around(at, side), fill);
        var wide = Design.Icons.GetStringSize(glyph, fontSize: 28).X;
        DrawString(Design.Icons, at + new Vector2(-wide / 2, 10), glyph, fontSize: 28, modulate: colour);
    }

    /// <summary>A square on the line, and a plate with the name where there is room for it.</summary>
    private void Sign(StationData station, List<Rect2> taken)
    {
        var at = ToScreen(new Point(station.X, station.Z));
        if (!new Rect2(Vector2.Zero, Size).Grow(100).HasPoint(at)) return;
        var (paper, ink) = (Design.Colour.Paper, Design.Colour.Ink);
        var wide = Design.SemiBold.GetStringSize(station.Name, fontSize: DesignTheme.NoteText).X + 28;
        foreach (var away in new[] { 54f, -54f, 100f, -100f })
        {
            var plate = new Rect2(at + new Vector2(-wide / 2, away - 19), new Vector2(wide, 38));
            if (taken.Any(r => r.Intersects(plate))) continue;
            taken.Add(plate.Grow(4));
            DrawLine(at, at + new Vector2(0, away - Mathf.Sign(away) * 19), ink, 2);
            DrawRect(plate, paper);
            DrawRect(plate, ink, false, 2);
            DrawString(Design.SemiBold, plate.Position + new Vector2(14, 26), station.Name, fontSize: DesignTheme.NoteText, modulate: ink);
            break;
        }
        DrawRect(Around(at, 18), ink);
        DrawRect(Around(at, 10), paper);
    }

    public override void _GuiInput(InputEvent input)
    {
        if (input is InputEventScreenTouch { Pressed: true } touch && TouchMode.IsOn) _fingers.Hold(touch.Index, _gesture.Take(touch.Position));
        if (input is InputEventMouseMotion motion && (motion.ButtonMask & MouseButtonMask.Right) != 0)
            _centre -= motion.Relative / _zoom;
        if (input is not InputEventMouseButton { Pressed: true } button) return;
        if (button.ButtonIndex == MouseButton.WheelUp) _zoom *= 1.25f;
        else if (button.ButtonIndex == MouseButton.WheelDown) _zoom /= 1.25f;
        else if (button.ButtonIndex == MouseButton.Left && !TouchMode.IsOn) Choose(button.Position);
    }

    private void Choose(Vector2 position)
    {
        var graph = _line.Graph;
        var point = Enumerable.Range(0, graph.Count).MinBy(i => ToScreen(graph[i]).DistanceTo(position));
        if (ToScreen(graph[point]).DistanceTo(position) > (TouchMode.IsOn ? 30 : 20)) return;
        // Through the registry, so the API can do the same.
        _registry["route.destination.point"].TryWrite(point);
        var reached = (graph[_line.DestinationPoint] - graph[point]).Length < TrackGraph.Spacing;
        _message.Text = reached ? "Destination set. The switches follow the route."
            : "That place cannot be reached without reversing.";
    }
}
