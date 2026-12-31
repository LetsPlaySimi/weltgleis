using System.Linq;
using Godot;
using Weltgleis.Core.Network;
using Weltgleis.Core.Signalling;
using Weltgleis.Core.Simulation;
using Weltgleis.Core.Variables;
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
    private string _message = TouchMode.IsOn ? "Tap a track to set the destination. One finger moves the map, two zoom."
        : "Click a track to set the destination. Wheel zooms, right button moves, M closes.";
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
        if (!TouchMode.IsOn) return;
        AddChild(_fingers);
        var margins = TouchMode.Margins(GetWindow());
        var close = new Button { Text = "Close", FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(110, 0) };
        close.Pressed += Toggle;
        AddChild(close);
        close.SetAnchorsAndOffsetsPreset(LayoutPreset.TopRight, LayoutPresetMode.Minsize, 14 + (int)Mathf.Max(margins.Top, margins.Right));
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
        _zoom = 0.9f * Mathf.Min(Size.X / box.Size.X, Size.Y / box.Size.Y);
    }

    public override void _Process(double delta)
    {
        if (Visible) QueueRedraw();
    }

    private Vector2 ToScreen(Point p) => Size / 2 + (new Vector2((float)p.X, (float)p.Z) - _centre) * _zoom;

    public override void _Draw()
    {
        var graph = _line.Graph;
        DrawRect(new Rect2(Vector2.Zero, Size), new Color(0.07f, 0.09f, 0.1f, 0.96f));
        for (var a = 0; a < graph.Count; a++)
            foreach (var b in graph.Neighbours(a))
                if (a < b)
                    DrawLine(ToScreen(graph[a]), ToScreen(graph[b]),
                        graph.Way(a, b).Service ? new Color(0.35f, 0.37f, 0.4f) : new Color(0.7f, 0.72f, 0.75f), 1.5f);

        for (var i = 1; i < _line.Points.Count; i++)
            DrawLine(ToScreen(graph[_line.Points[i - 1]]), ToScreen(graph[_line.Points[i]]), Colors.Gold, 3);

        foreach (var signal in _signals.Signals)
            if (signal.IsMain && signal.RouteDistance is not null)
                DrawCircle(ToScreen(signal.At), 4, signal.State switch
                {
                    Indication.Proceed => Colors.LimeGreen,
                    Indication.Slow => Colors.Orange,
                    _ => Colors.OrangeRed,
                });

        var front = _line.PoseAt(_train.Position);
        DrawCircle(ToScreen(new Point(front.X, front.Z)), 7, Colors.Red);
        DrawCircle(ToScreen(graph[_line.DestinationPoint]), 7, Colors.Gold);

        var font = ThemeDB.FallbackFont;
        foreach (var station in graph.Data.Stations)
            DrawString(font, ToScreen(new Point(station.X, station.Z)) + new Vector2(12, 0), station.Name,
                fontSize: 18, modulate: Colors.SkyBlue);
        DrawString(font, new Vector2(16, Size.Y - 40), _message, fontSize: 18);
        DrawString(font, new Vector2(16, Size.Y - 16), graph.Data.Attribution, fontSize: 14, modulate: Colors.Gray);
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
        _message = reached ? "Destination set. The switches follow the route."
            : "That place cannot be reached without reversing.";
    }
}
