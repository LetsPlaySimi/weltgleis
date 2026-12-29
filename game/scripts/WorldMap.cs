using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using Weltgleis.Geo;

namespace Weltgleis.Game;

/// <summary>
/// Map of the world to choose where to drive: a click on two stations makes a new route. Also lists the routes that
/// are there. The background pictures come from OpenStreetMap, and only those in view are fetched.
/// </summary>
public partial class WorldMap : Control
{
    /// <summary>A route that comes with the game.</summary>
    public sealed record BuiltIn(string Id, string Name);

    private const float PanelWidth = 400;
    private const int KeptTextures = 400;
    private const double Retry = 3; // s
    private const string Clear = "Delete downloaded map data", ClearSure = "Sure? The routes stay.";

    private static readonly Color Start = new(0.1f, 0.6f, 0.2f), End = new(0.85f, 0.2f, 0.1f), Made = new(0.1f, 0.35f, 0.8f);

    // Where the player was looking; kept when the scene restarts.
    private static (double X, double Y) _centre = WebMercator.FromGeo(new(51, 10));
    private static double _zoom = 6;
    private static GeoPoint? _from, _to;

    private sealed class Tile
    {
        public Texture2D? Picture;
        public double AskAgain;
        public ulong Used;
    }

    private readonly RouteStore _store;
    private readonly RouteBuilder _builder;
    private readonly string _cache, _current;
    private readonly IReadOnlyList<BuiltIn> _builtIn;
    private readonly Action<string> _drive;
    private readonly MapTiles _tiles;
    private readonly CancellationTokenSource _closed = new();
    private readonly Dictionary<(int Zoom, int X, int Y), Tile> _pictures = [];
    private readonly ConcurrentQueue<((int, int, int) Key, byte[] Png)> _arrived = new();
    private volatile HashSet<(int, int, int)> _inView = [];
    private Vector2? _pressed;
    private bool _dragged;
    private RouteJob? _shown;
    private string _message = "";
    private IReadOnlyList<RouteInfo> _made = [];
    private RouteRequest? _interrupted;

    private readonly Label _status = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart };
    private readonly Label _storage = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart };
    private readonly ProgressBar _bar = new() { MaxValue = 1, Step = 0.001 };
    private readonly Button _make = Button("Make this route"), _cancel = Button("Stop"), _continue = Button("Continue the interrupted route"),
        _clear = Button(Clear);
    private readonly VBoxContainer _routes = new();

    /// <param name="drive">Called with the id of the route to drive.</param>
    public WorldMap(RouteStore store, string cache, ServiceAddresses addresses, IReadOnlyList<BuiltIn> builtIn, string current,
        Action<string> drive)
    {
        (_store, _cache, _builtIn, _current, _drive) = (store, cache, builtIn, current, drive);
        _builder = new RouteBuilder(store, cache, addresses);
        _tiles = new MapTiles(Path.Combine(cache, "map"), addresses.MapTiles);
        Visible = false;
        MouseFilter = MouseFilterEnum.Stop;
        ClipContents = true;
    }

    private static Button Button(string text) => new() { Text = text, FocusMode = FocusModeEnum.None };

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var panel = new PanelContainer { CustomMinimumSize = new Vector2(PanelWidth, 0), MouseFilter = MouseFilterEnum.Stop };
        panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = new Color(0.12f, 0.13f, 0.15f) });
        AddChild(panel);
        panel.SetAnchorsAndOffsetsPreset(LayoutPreset.LeftWide);
        var margin = new MarginContainer();
        foreach (var side in new[] { "left", "right", "top", "bottom" }) margin.AddThemeConstantOverride($"margin_{side}", 12);
        panel.AddChild(margin);
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 10);
        margin.AddChild(column);

        var title = new Label { Text = "World map" };
        title.AddThemeFontSizeOverride("font_size", 24);
        var scroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        _routes.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        scroll.AddChild(_routes);
        foreach (var control in new Control[] { title, _status, _make, _bar, _cancel, _continue, new HSeparator(),
            new Label { Text = "Routes" }, scroll, new HSeparator(), _storage, _clear, new Label { Text = "F4 or Esc closes the map." } })
            column.AddChild(control);

        _make.Pressed += () => Begin(new RouteRequest(_from!.Value, _to!.Value));
        _continue.Pressed += () =>
        {
            if (_interrupted is { } request) Begin(request);
        };
        _cancel.Pressed += () => _shown?.Cancel();
        _clear.Pressed += () =>
        {
            if (_clear.Text != ClearSure)
            {
                _clear.Text = ClearSure;
                return;
            }
            foreach (var folder in new[] { "osm", "dem", "map" })
                if (Directory.Exists(Path.Combine(_cache, folder))) Directory.Delete(Path.Combine(_cache, folder), recursive: true);
            ListRoutes();
        };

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

        _shown = RouteJob.Current is { IsRunning: true } running ? running : null;
    }

    public override void _ExitTree()
    {
        _closed.Cancel();
        _tiles.Dispose();
    }

    public void Toggle()
    {
        Visible = !Visible;
        if (Visible) ListRoutes();
    }

    /// <summary>Shows a place, for example where the train is.</summary>
    public static void LookAt(GeoPoint place, double zoom) => (_centre, _zoom) = (WebMercator.FromGeo(place), zoom);

    private void Begin(RouteRequest request)
    {
        (_from, _to, _message) = (request.From, request.To, "");
        _shown = RouteJob.Start(_builder, request);
    }

    private void ListRoutes()
    {
        foreach (var child in _routes.GetChildren()) child.QueueFree();
        void Row(string id, string text, string tip, bool own)
        {
            var row = new HBoxContainer();
            var drive = Button(text);
            drive.TooltipText = tip;
            drive.Alignment = HorizontalAlignment.Left;
            drive.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            drive.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            drive.Disabled = id == _current;
            drive.Pressed += () =>
            {
                _message = $"Opening {text} ...";
                _drive(id);
            };
            row.AddChild(drive);
            if (own && id != _current)
            {
                var delete = Button("Delete");
                delete.Pressed += () =>
                {
                    // Making it again takes a while, so ask once more.
                    if (delete.Text == "Delete")
                    {
                        delete.Text = "Sure?";
                        return;
                    }
                    _store.Delete(id);
                    ListRoutes();
                };
                row.AddChild(delete);
            }
            _routes.AddChild(row);
        }
        foreach (var route in _builtIn) Row(route.Id, route.Name, "Comes with the game", own: false);
        (_made, _interrupted) = (_store.List(), _store.Interrupted);
        foreach (var route in _made)
            Row(route.Id, $"{route.Name}  ({route.Length / 1000:0.0} km)", route.Attribution, own: true);

        _clear.Text = Clear;
        var free = Downloader.FreeSpace(_cache) is { } bytes ? $", {bytes / 1e9:0} GB free" : "";
        _storage.Text = $"Downloaded map data {RouteStore.SizeOf(_cache) / 1e6:0} MB{free}";
    }

    public override void _Process(double delta)
    {
        if (!Visible) return;
        while (_arrived.TryDequeue(out var tile))
        {
            var image = new Image();
            if (image.LoadPngFromBuffer(tile.Png) == Error.Ok && _pictures.TryGetValue(tile.Key, out var entry))
                entry.Picture = ImageTexture.CreateFromImage(image);
        }

        if (_shown is { IsRunning: false } done)
        {
            _message = done.Result.Result is { } made ? $"{made.Name} is ready. Choose it below." : done.Problem ?? "";
            if (done.Result.Result is not null) (_from, _to) = (null, null);
            _shown = null;
            ListRoutes();
        }
        var running = _shown is not null;
        _bar.Visible = _cancel.Visible = running;
        _continue.Visible = !running && _interrupted is not null;
        _clear.Disabled = running;
        var distance = _from is { } a && _to is { } b ? a.DistanceTo(b) : 0;
        _make.Visible = !running && distance > 0;
        _make.Disabled = distance > RouteBuilder.LongestDistance;
        if (_shown is { } job)
        {
            var progress = job.Progress;
            _bar.Value = progress.Fraction;
            _status.Text = $"{progress.Stage}\n{progress.Received / 1e6:0} MB downloaded. You can close the map and drive meanwhile.";
        }
        else
        {
            var next = _from is null ? "Click the station where you want to start."
                : _to is null ? "Now click the destination."
                : distance > RouteBuilder.LongestDistance
                    ? $"{distance / 1000:0} km in a straight line. Up to {RouteBuilder.LongestDistance / 1000:0} km are possible for now."
                    : $"{distance / 1000:0.0} km in a straight line. A click starts over.";
            _status.Text = _message.Length > 0 ? $"{_message}\n\n{next}" : next;
        }
        QueueRedraw();
    }

    private double WorldSize => MapTiles.Size * Math.Pow(2, _zoom);

    private Vector2 Middle => new((Size.X + PanelWidth) / 2, Size.Y / 2);

    private Vector2 ToScreen(double x, double y) =>
        Middle + new Vector2((float)((x - _centre.X) * WorldSize), (float)((y - _centre.Y) * WorldSize));

    private Vector2 ToScreen(GeoPoint place)
    {
        var (x, y) = WebMercator.FromGeo(place);
        return ToScreen(x, y);
    }

    private (double X, double Y) ToWorld(Vector2 screen) =>
        (_centre.X + (screen.X - Middle.X) / WorldSize, _centre.Y + (screen.Y - Middle.Y) / WorldSize);

    public override void _Draw()
    {
        DrawRect(new Rect2(Vector2.Zero, Size), new Color(0.66f, 0.83f, 0.87f));
        DrawTiles();

        foreach (var route in _made)
            DrawLine(ToScreen(route.From), ToScreen(route.To), Made, 3, antialiased: true);
        if (_from is { } from && _to is { } to) DrawLine(ToScreen(from), ToScreen(to), new Color(0, 0, 0, 0.5f), 2, antialiased: true);
        if (_from is { } start) Mark(start, Start);
        if (_to is { } end) Mark(end, End);

        void Mark(GeoPoint place, Color colour)
        {
            DrawCircle(ToScreen(place), 10, Colors.White, antialiased: true);
            DrawCircle(ToScreen(place), 7, colour, antialiased: true);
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

    public override void _Input(InputEvent input)
    {
        if (!Visible || input is not InputEventKey key) return;
        // The simulation waits while the map is open, so no key may reach the train.
        GetViewport().SetInputAsHandled();
        if (key is { Pressed: true, Echo: false, Keycode: Key.F4 or Key.Escape }) Toggle();
    }

    public override void _GuiInput(InputEvent input)
    {
        switch (input)
        {
            case InputEventMouseMotion motion when _pressed is { } from:
                if (motion.Position.DistanceTo(from) > 5) _dragged = true;
                if (_dragged) Move(motion.Relative);
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Left or MouseButton.Right } button:
                if (!button.Pressed && _pressed is not null && !_dragged && button.ButtonIndex == MouseButton.Left) Choose(button.Position);
                (_pressed, _dragged) = (button.Pressed ? button.Position : null, false);
                break;
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp } wheel: Zoom(0.5, wheel.Position); break;
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelDown } wheel: Zoom(-0.5, wheel.Position); break;
        }
    }

    private void Move(Vector2 pixels) => _centre = (Math.Clamp(_centre.X - pixels.X / WorldSize, 0, 1),
        Math.Clamp(_centre.Y - pixels.Y / WorldSize, 0, 1));

    private void Zoom(double steps, Vector2 at)
    {
        var fixedPoint = ToWorld(at);
        _zoom = Math.Clamp(_zoom + steps, 3, MapTiles.MaxZoom);
        var moved = ToWorld(at);
        _centre = (Math.Clamp(_centre.X + fixedPoint.X - moved.X, 0, 1), Math.Clamp(_centre.Y + fixedPoint.Y - moved.Y, 0, 1));
    }

    private void Choose(Vector2 position)
    {
        if (_shown is not null) return;
        var (x, y) = ToWorld(position);
        if (x is < 0 or > 1 || y is < 0 or > 1) return;
        var place = WebMercator.ToGeo(x, y);
        _message = "";
        if (_from is null || _to is not null) (_from, _to) = (place, null);
        else _to = place;
    }
}
