using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using Weltgleis.Game.Touch;
using Weltgleis.Geo;

namespace Weltgleis.Game;

/// <summary>
/// Map of the world with the railway network on it. What the lines look like and what a click does is up to the page
/// that uses it. The background pictures come from OpenStreetMap, and only those in view are fetched.
/// </summary>
public partial class RailMap : Control
{
    private const int KeptTextures = 400;
    private const double Retry = 3;                                             // s
    private static readonly float Reach = TouchMode.IsOn ? 20 : 10;             // pixels from a line or station that still count
    private const double AllStations = 11.5, Junctions = 9;                     // zoom from which names are shown

    /// <summary>How to draw a section, or null to leave it out.</summary>
    public readonly record struct Look(Color Colour, float Width);

    // Where the player was looking; the same on every page.
    private static (double X, double Y) _centre = WebMercator.FromGeo(new(51.1, 10.2));
    private static double _zoom = 6.5;

    private sealed class Tile
    {
        public Texture2D? Picture;
        public double AskAgain;
        public ulong Used;
    }

    /// <summary>A section with its course in web map coordinates.</summary>
    private sealed record Line(NetworkSection Section, (double X, double Y)[] Points, double Left, double Top, double Right, double Bottom);

    private readonly MapTiles _tiles;
    private readonly float _panel;
    private readonly CancellationTokenSource _closed = new();
    private readonly Dictionary<(int Zoom, int X, int Y), Tile> _pictures = [];
    private readonly ConcurrentQueue<((int, int, int) Key, byte[] Png)> _arrived = new();
    private volatile HashSet<(int, int, int)> _inView = [];
    private List<Line> _lines = [];
    private List<(NetworkStation Station, (double X, double Y) At, bool Junction)> _stations = [];
    private readonly Fingers _fingers = new();
    private readonly Gesture _gesture;
    private Vector2? _pressed;
    private bool _dragged;
    private double _sinceDrawn;

    /// <param name="tiles">Shared by all maps; the map does not dispose it.</param>
    /// <param name="panel">Width of the panel that covers the left side.</param>
    public RailMap(MapTiles tiles, float panel)
    {
        (_tiles, _panel) = (tiles, panel);
        MouseFilter = MouseFilterEnum.Stop;
        ClipContents = true;
        _gesture = new Gesture(Move, (factor, at) => Zoom(Math.Log2(factor), at), at =>
        {
            Click(at, shift: false);
            // Without a mouse that points at it first, this is the way to learn more about a section.
            Point(SectionAt(at));
        });
    }

    public Func<NetworkSection, Look?> Style { get; set; } = _ => null;
    /// <summary>Whether stations can be clicked. They are easier to hit then and always have a dot.</summary>
    public bool PicksStations { get; init; }
    /// <summary>Stations to show with a number, in order.</summary>
    public IReadOnlyList<NetworkStation> Numbered { get; set; } = [];
    /// <summary>The section, and whether Shift was held.</summary>
    public event Action<NetworkSection, bool>? SectionClicked;
    public event Action<NetworkStation>? StationClicked;
    /// <summary>What the mouse points at.</summary>
    public NetworkSection? Pointed { get; private set; }

    public static double ZoomLevel => _zoom;

    public void Show(RailNetwork network)
    {
        _lines = network.Sections.Select(section =>
        {
            var points = section.Points.Select(WebMercator.FromGeo).ToArray();
            return new Line(section, points, points.Min(p => p.X), points.Min(p => p.Y), points.Max(p => p.X), points.Max(p => p.Y));
        }).ToList();
        var ends = network.Sections.SelectMany(s => new[] { s.Stations[0], s.Stations[^1] }).ToHashSet();
        _stations = network.Stations.OrderByDescending(s => ends.Contains(s.Id))
            .Select(s => (s, WebMercator.FromGeo(s.At), ends.Contains(s.Id))).ToList();
        QueueRedraw();
    }

    /// <summary>Moves so that all these places are in view.</summary>
    public void LookAt(IEnumerable<GeoPoint> places)
    {
        var points = places.Select(WebMercator.FromGeo).ToList();
        if (points.Count == 0) return;
        var (left, right, top, bottom) = (points.Min(p => p.X), points.Max(p => p.X), points.Min(p => p.Y), points.Max(p => p.Y));
        _centre = ((left + right) / 2, (top + bottom) / 2);
        var (width, height) = (Math.Max(200, Size.X - _panel) * 0.8, Math.Max(200, Size.Y) * 0.8);
        _zoom = Math.Clamp(Math.Log2(Math.Min(width / Math.Max(right - left, 1e-9), height / Math.Max(bottom - top, 1e-9)) / MapTiles.Size), 3, 13);
        QueueRedraw();
    }

    /// <summary>The part of the world in view.</summary>
    public GeoBox View()
    {
        var (left, top) = ToWorld(new Vector2(_panel, 0));
        var (right, bottom) = ToWorld(Size);
        var (a, b) = (WebMercator.ToGeo(Math.Max(0, left), Math.Min(1, bottom)), WebMercator.ToGeo(Math.Min(1, right), Math.Max(0, top)));
        return new GeoBox(a.Latitude, a.Longitude, b.Latitude, b.Longitude);
    }

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_fingers);
        // Must stay visible on the map, see the tile usage policy.
        var credit = new LinkButton { Text = MapTiles.Attribution, Uri = MapTiles.AttributionLink, FocusMode = FocusModeEnum.None };
        credit.AddThemeColorOverride("font_color", Colors.Black);
        var plate = new PanelContainer();
        plate.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color(1, 1, 1, 0.8f),
            ContentMarginLeft = 6,
            ContentMarginRight = 6,
        });
        plate.AddChild(credit);
        AddChild(plate);
        plate.SetAnchorsAndOffsetsPreset(LayoutPreset.BottomRight, LayoutPresetMode.Minsize);
        plate.GrowHorizontal = GrowDirection.Begin;
        plate.GrowVertical = GrowDirection.Begin;
        MouseExited += () => Point(null);
    }

    public override void _ExitTree() => _closed.Cancel();

    public override void _Process(double delta)
    {
        while (_arrived.TryDequeue(out var tile))
        {
            var image = new Image();
            if (image.LoadPngFromBuffer(tile.Png) == Error.Ok && _pictures.TryGetValue(tile.Key, out var entry))
                entry.Picture = ImageTexture.CreateFromImage(image);
            QueueRedraw();
        }
        // Drawing again now and then asks for pictures that did not come.
        if ((_sinceDrawn += delta) > 1) QueueRedraw();
    }

    private double WorldSize => MapTiles.Size * Math.Pow(2, _zoom);

    private Vector2 Middle => new((Size.X + _panel) / 2, Size.Y / 2);

    private Vector2 ToScreen(double x, double y) =>
        Middle + new Vector2((float)((x - _centre.X) * WorldSize), (float)((y - _centre.Y) * WorldSize));

    private (double X, double Y) ToWorld(Vector2 screen) =>
        (_centre.X + (screen.X - Middle.X) / WorldSize, _centre.Y + (screen.Y - Middle.Y) / WorldSize);

    public override void _Draw()
    {
        _sinceDrawn = 0;
        DrawRect(new Rect2(Vector2.Zero, Size), new Color(0.66f, 0.83f, 0.87f));
        DrawTiles();
        // A light veil, so that the network stands out.
        DrawRect(new Rect2(Vector2.Zero, Size), new Color(1, 1, 1, 0.35f));

        // Wide lines are the important ones and come last.
        foreach (var (line, look) in InView().Select(l => (Line: l, Look: Style(l.Section))).Where(p => p.Look is not null)
            .OrderBy(p => p.Look!.Value.Width))
        {
            var width = look!.Value.Width * (_zoom < 7.5 ? 0.6f : 1);
            if (OnScreen(line) is not { Length: > 1 } points) continue;
            if (line.Section == Pointed) DrawPolyline(points, new Color(1, 1, 1, 0.9f), width + 5, antialiased: true);
            DrawPolyline(points, look.Value.Colour, width, antialiased: true);
        }
        DrawStations();
    }

    private IEnumerable<Line> InView()
    {
        var (left, top) = ToWorld(Vector2.Zero);
        var (right, bottom) = ToWorld(Size);
        return _lines.Where(l => l.Right >= left && l.Left <= right && l.Bottom >= top && l.Top <= bottom);
    }

    /// <summary>The course in pixels, without steps too small to see.</summary>
    private Vector2[] OnScreen(Line line)
    {
        var points = new List<Vector2>(line.Points.Length);
        for (var i = 0; i < line.Points.Length; i++)
        {
            var point = ToScreen(line.Points[i].X, line.Points[i].Y);
            if (points.Count == 0 || points[^1].DistanceTo(point) > 2) points.Add(point);
            else if (i == line.Points.Length - 1 && points.Count > 1) points[^1] = point;
        }
        return [.. points];
    }

    private void DrawStations()
    {
        var font = ThemeDB.FallbackFont;
        var taken = new List<Rect2>();
        void Name(string text, Vector2 at, int size)
        {
            var box = new Rect2(at + new Vector2(8, -size), font.GetStringSize(text, fontSize: size) + new Vector2(6, 4));
            if (taken.Any(t => t.Intersects(box))) return;
            taken.Add(box);
            DrawStringOutline(font, at + new Vector2(8, 5), text, fontSize: size, size: 6, modulate: new Color(1, 1, 1, 0.9f));
            DrawString(font, at + new Vector2(8, 5), text, fontSize: size, modulate: new Color(0.1f, 0.1f, 0.15f));
        }

        for (var i = 0; i < Numbered.Count; i++)
        {
            var (x, y) = WebMercator.FromGeo(Numbered[i].At);
            var at = ToScreen(x, y);
            DrawCircle(at, 13, Colors.White, antialiased: true);
            DrawCircle(at, 11, new Color(0.8f, 0.15f, 0.1f), antialiased: true);
            var number = (i + 1).ToString();
            DrawString(font, at + new Vector2(-font.GetStringSize(number, fontSize: 15).X / 2, 5), number, fontSize: 15);
            Name(Numbered[i].Name, at + new Vector2(8, 0), 17);
        }
        var zoom = _zoom + (PicksStations ? 1.5 : 0);
        if (zoom < Junctions) return;
        foreach (var (station, place, junction) in _stations)
        {
            if (!junction && zoom < AllStations || Numbered.Contains(station)) continue;
            var at = ToScreen(place.X, place.Y);
            if (at.X < _panel || at.Y < 0 || at.X > Size.X || at.Y > Size.Y) continue;
            DrawCircle(at, junction ? 5 : 4, Colors.White, antialiased: true);
            DrawCircle(at, junction ? 3.5f : 2.5f, new Color(0.1f, 0.1f, 0.15f), antialiased: true);
            Name(station.Name, at, junction ? 14 : 12);
        }
    }

    private void DrawTiles()
    {
        var zoom = Math.Clamp((int)Math.Round(_zoom), 0, MapTiles.MaxZoom);
        var count = 1 << zoom;
        var (left, top) = ToWorld(Vector2.Zero);
        var (right, bottom) = ToWorld(Size);
        var now = Time.GetTicksMsec() / 1000.0;
        var frame = Engine.GetProcessFrames();
        var wanted = new List<(int Zoom, int X, int Y)>();
        for (var y = Math.Max(0, (int)Math.Floor(top * count)); y <= Math.Min(count - 1, (int)Math.Floor(bottom * count)); y++)
            for (var x = Math.Max(0, (int)Math.Floor(left * count)); x <= Math.Min(count - 1, (int)Math.Floor(right * count)); x++)
                wanted.Add((zoom, x, y));
        _inView = [.. wanted];

        // From the middle outwards, as that is where the player looks.
        foreach (var key in wanted.OrderBy(k => Math.Abs((k.X + 0.5) / count - _centre.X) + Math.Abs((k.Y + 0.5) / count - _centre.Y)))
        {
            if (!_pictures.TryGetValue(key, out var tile)) _pictures[key] = tile = new Tile();
            tile.Used = frame;
            if (tile.Picture is null && now >= tile.AskAgain)
            {
                tile.AskAgain = double.PositiveInfinity;
                _ = Fetch(key, tile);
            }

            var corner = ToScreen((double)key.X / count, (double)key.Y / count);
            var place = new Rect2(corner, ToScreen((key.X + 1.0) / count, (key.Y + 1.0) / count) - corner);
            if (tile.Picture is not null) DrawTextureRect(tile.Picture, place, false);
            else DrawPart(key, place, frame);
        }

        if (_pictures.Count <= KeptTextures) return;
        foreach (var (key, _) in _pictures.Where(p => p.Value.Used < frame && p.Value.Picture is not null)
            .OrderBy(p => p.Value.Used).Take(KeptTextures / 4).ToList())
            _pictures.Remove(key);
    }

    /// <summary>Fills a tile that is still on its way with an enlarged piece of a coarser one.</summary>
    private void DrawPart((int Zoom, int X, int Y) key, Rect2 place, ulong frame)
    {
        for (var up = 1; up <= Math.Min(6, key.Zoom); up++)
        {
            if (!_pictures.TryGetValue((key.Zoom - up, key.X >> up, key.Y >> up), out var tile) || tile.Picture is null) continue;
            tile.Used = frame;
            var size = (float)MapTiles.Size / (1 << up);
            var (x, y) = (key.X & ((1 << up) - 1), key.Y & ((1 << up) - 1));
            DrawTextureRectRegion(tile.Picture, place, new Rect2(x * size, y * size, size, size));
            return;
        }
    }

    private async Task Fetch((int Zoom, int X, int Y) key, Tile tile)
    {
        try
        {
            var png = await Task.Run(() => _tiles.GetAsync(key.Zoom, key.X, key.Y, () => _inView.Contains(key), _closed.Token));
            if (png is not null) _arrived.Enqueue((key, png));
            tile.AskAgain = Time.GetTicksMsec() / 1000.0 + Retry;
        }
        catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException)
        {
            // The map is gone.
        }
    }

    public override void _GuiInput(InputEvent input)
    {
        switch (input)
        {
            case InputEventScreenTouch { Pressed: true } touch when TouchMode.IsOn: _fingers.Hold(touch.Index, _gesture.Take(touch.Position)); break;
            case InputEventMouseMotion or InputEventMouseButton { ButtonIndex: MouseButton.Left or MouseButton.Right } when TouchMode.IsOn: break;
            case InputEventMouseMotion motion:
                if (_pressed is { } from)
                {
                    if (motion.Position.DistanceTo(from) > 5) _dragged = true;
                    if (_dragged) Move(motion.Relative);
                }
                else
                    Point(SectionAt(motion.Position));
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Left or MouseButton.Right } button:
                if (!button.Pressed && _pressed is not null && !_dragged && button.ButtonIndex == MouseButton.Left)
                    Click(button.Position, button.ShiftPressed);
                (_pressed, _dragged) = (button.Pressed ? button.Position : null, false);
                break;
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp } wheel: Zoom(0.5, wheel.Position); break;
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelDown } wheel: Zoom(-0.5, wheel.Position); break;
        }
    }

    private void Click(Vector2 at, bool shift)
    {
        if (PicksStations)
        {
            var near = _stations.Select(s => (s.Station, Distance: ToScreen(s.At.X, s.At.Y).DistanceTo(at)))
                .Where(s => s.Distance < 2 * Reach).OrderBy(s => s.Distance).FirstOrDefault();
            if (near.Station is not null) StationClicked?.Invoke(near.Station);
        }
        else if (SectionAt(at) is { } section) SectionClicked?.Invoke(section, shift);
    }

    private void Point(NetworkSection? section)
    {
        if (section == Pointed) return;
        Pointed = section;
        QueueRedraw();
    }

    private NetworkSection? SectionAt(Vector2 place)
    {
        var (best, nearest) = ((NetworkSection?)null, Reach);
        foreach (var line in InView())
        {
            if (Style(line.Section) is null) continue;
            var points = OnScreen(line);
            for (var i = 1; i < points.Length; i++)
            {
                var distance = Geometry2D.GetClosestPointToSegment(place, points[i - 1], points[i]).DistanceTo(place);
                if (distance < nearest) (best, nearest) = (line.Section, distance);
            }
        }
        return best;
    }

    private void Move(Vector2 pixels)
    {
        _centre = (Math.Clamp(_centre.X - pixels.X / WorldSize, 0, 1), Math.Clamp(_centre.Y - pixels.Y / WorldSize, 0, 1));
        QueueRedraw();
    }

    private void Zoom(double steps, Vector2 at)
    {
        var fixedPoint = ToWorld(at);
        _zoom = Math.Clamp(_zoom + steps, 3, MapTiles.MaxZoom);
        var moved = ToWorld(at);
        _centre = (Math.Clamp(_centre.X + fixedPoint.X - moved.X, 0, 1), Math.Clamp(_centre.Y + fixedPoint.Y - moved.Y, 0, 1));
        Point(SectionAt(at));
        QueueRedraw();
    }
}
