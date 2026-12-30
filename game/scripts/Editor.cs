using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Weltgleis.Core.Network;
using Weltgleis.Core.Signalling;
using Weltgleis.Core.Terrain;
using Weltgleis.Geo.Packs;
using Signal = Weltgleis.Core.Signalling.Signal;

namespace Weltgleis.Game;

/// <summary>
/// The editor for scenery packs: flies freely over a route, places things, shapes the ground and takes away what the map
/// got wrong. Every change goes into the pack that the player is working on; the route itself stays as it is.
/// </summary>
public partial class Editor : Node3D
{
    /// <param name="Drive">Goes back to the train.</param>
    /// <param name="Leave">Goes to the main menu.</param>
    public sealed record Actions(Action Drive, Action Leave);

    internal enum Tool { Select, Place, Ground, Clear }

    /// <summary>What the brush does. Lower is a raise with the opposite sign.</summary>
    internal enum Brush { Raise, Lower, Level, Smooth, Water, Cover }

    /// <summary>What a click met.</summary>
    /// <param name="Source">The pack that a placed thing belongs to.</param>
    internal readonly record struct Hit(Vector3 At, float Distance, PackObject? Thing = null, PackView? Source = null, PlatformPiece? Platform = null);

    private const float SaveAfter = 1; // s without another change
    private const float HandleReach = 14; // pixels
    private const float Farthest = 3000; // m that a click reaches

    private readonly NetworkView _route;
    private readonly Library _library;
    private readonly Actions _actions;
    private readonly Camera3D _camera = new() { Far = 5000, Near = 0.2f, Fov = 65 };
    private readonly EditorPanel _panel;
    private readonly Node3D _marks = new();
    private readonly MeshInstance3D _ring = new() { Mesh = new ImmediateMesh(), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
    private readonly SignalRules _rules = Library.LoadSignalRules();
    private SignalView? _signalView;
    private Interlocking _signals = null!;
    private float _yaw, _pitch = -0.35f, _speed = 25;

    private readonly Stack<PackChanges> _undo = new(), _redo = new();
    private PackView? _view;
    private bool _unsaved;
    private double _sinceChange;
    private (string What, double At) _lastEdit;

    // The landscape is computed again in the background, one revision after the other.
    private readonly List<(Point At, double Radius)> _changed = [];
    private bool _signalsChanged;
    private Task<NetworkView.Revision>? _revising;

    private readonly List<Point> _course = [];
    private Hit? _courseStart;
    private Node3D? _ghost;
    private bool _dragging, _dragged, _painting;
    private int _handle = -1;
    private Vector2 _mouse, _pressedAt;
    private Point _lastStroke;
    private double _strokeHeight, _sinceStroke;
    private double _extraTurn;

    internal Editor(NetworkView route, Library library, Vector3 at, float yaw, Actions actions)
    {
        (_route, _library, _actions, _yaw) = (route, library, actions, yaw);
        _camera.Position = at;
        _panel = new EditorPanel(this, library);
    }

    // ---- State that the panel shows and changes

    internal Action Drive => _actions.Drive;
    internal Action Leave => _actions.Leave;

    internal Pack? Pack { get; private set; }
    internal NetworkView Route => _route;
    internal SignalRules Rules => _rules;
    internal Tool Current { get; private set; }
    internal PackObject? Selected { get; private set; }
    /// <summary>Something from the map: a <see cref="Building"/>, <see cref="PlatformPiece"/>, <see cref="Signal"/> or another <see cref="PackView"/>.</summary>
    internal object? Found { get; private set; }
    /// <summary>What the next click places. Its place does not matter.</summary>
    internal PackObject? Template { get; private set; }
    internal bool FollowTrack { get; set; } = true;
    internal Brush Shape { get; set; }
    internal LandCover Cover { get; set; } = LandCover.Meadow;
    internal ClearKind? Clears { get; set; } = ClearKind.Trees;
    internal double Radius { get; set; } = 20;
    internal double Strength { get; set; } = 1;
    internal bool CanUndo => _undo.Count > 0;
    internal bool CanRedo => _redo.Count > 0;

    public override void _Ready()
    {
        AddChild(_camera);
        _camera.MakeCurrent();
        AddChild(_marks);
        AddChild(_ring);
        AddChild(_panel);
        ShowSignals();
    }

    // ---- Packs

    /// <summary>Starts to work on a pack.</summary>
    internal void Open(Pack pack)
    {
        _route.Packs.RemoveAll(v =>
        {
            if (v.Pack.Info.Id != pack.Info.Id) return false;
            v.QueueFree();
            return true;
        });
        Pack = pack;
        _view = new PackView(pack);
        _route.AddChild(_view);
        _route.Packs.Add(_view);
        foreach (var _ in _view.Build(_route)) { }
        _undo.Clear();
        _redo.Clear();
        // A copy may differ from what was shown before, for example after an update.
        foreach (var place in Places(PackChanges.Empty, pack.Changes)) _changed.Add(place);
        Choose(Tool.Select);
    }

    /// <summary>Everything that is in the pack besides its changes, such as its name.</summary>
    internal void Describe(PackInfo info)
    {
        Pack = Pack! with { Info = info };
        (_unsaved, _sinceChange) = (true, 0);
    }

    internal (string File, Pack Pack) AddFile(string source, FileCredit credit)
    {
        var (pack, file) = _library.Packs.AddFile(Pack!, source, credit);
        Pack = pack;
        // The view keeps what it has read, but not what it did not find.
        _unsaved = true;
        return (file, pack);
    }

    internal void Save()
    {
        if (Pack is null || !_unsaved) return;
        _unsaved = false;
        try
        {
            Pack = _library.Packs.Save(Pack);
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException)
        {
            _panel.Say($"Cannot save: {e.Message}");
        }
    }

    /// <summary>Saves, waits for the landscape and goes.</summary>
    internal async void Go(Action where)
    {
        SetProcess(false);
        SetProcessUnhandledInput(false);
        _panel.Visible = false;
        Save();
        if (_revising is { } running)
        {
            await Task.WhenAny(running);
            Finish(running);
        }
        if (Pack is { } pack)
        {
            // Nobody needs an empty pack that was only opened to look around.
            if (pack.Changes.IsEmpty && !_library.Packs.IsPublished(pack.Info.Id))
            {
                _library.Packs.DeleteOwn(pack.Info.Id);
                _route.Packs.Remove(_view!);
                _view!.QueueFree();
            }
            else _library.Packs.Tidy(pack);
        }
        if (_changed.Count > 0 || _signalsChanged)
        {
            var packs = _route.Packs.Select(v => v.Pack).ToList();
            var places = _changed.ToList();
            var last = Task.Run(() => _route.Revise(packs, places));
            await Task.WhenAny(last);
            Finish(last);
        }
        where();
    }

    // ---- Changes

    /// <param name="what">Changes with the same name shortly after each other are undone together.</param>
    internal void Change(PackChanges next, string? what = null)
    {
        if (Pack is null) return;
        var now = Time.GetTicksMsec() / 1000.0;
        if (what is null || what != _lastEdit.What || now - _lastEdit.At > 1.5)
        {
            _undo.Push(Pack.Changes);
            _redo.Clear();
        }
        _lastEdit = (what ?? "", now);
        Apply(next);
    }

    private void Apply(PackChanges next)
    {
        foreach (var place in Places(Pack!.Changes, next)) _changed.Add(place);
        _signalsChanged |= !ReferenceEquals(Pack.Changes.Signals, next.Signals)
            || !SignalsOf(Pack.Changes).SequenceEqual(SignalsOf(next), ReferenceEqualityComparer.Instance);
        Pack = Pack with { Changes = next };
        _view!.Update(Pack, _route);
        (_unsaved, _sinceChange) = (true, 0);
        if (Selected is { } thing && !next.Objects.Contains(thing, ReferenceEqualityComparer.Instance)) Selected = null;
        Mark();
    }

    private static IEnumerable<PackObject> SignalsOf(PackChanges changes) => changes.Objects.Where(o => o.Kind == ObjectCatalog.Signal);

    internal void Undo() => Step(_undo, _redo);
    internal void Redo() => Step(_redo, _undo);

    private void Step(Stack<PackChanges> from, Stack<PackChanges> to)
    {
        if (Pack is null || !from.TryPop(out var changes)) return;
        to.Push(Pack.Changes);
        _lastEdit = default;
        Apply(changes);
        _panel.Refresh();
    }

    /// <summary>Puts another version of a thing in its place. Null takes it away.</summary>
    internal void Replace(PackObject old, PackObject? @new, string? what = null)
    {
        var changes = Pack!.Changes;
        var i = Array.FindIndex(changes.Objects, o => ReferenceEquals(o, old));
        if (i < 0) return;
        var selected = ReferenceEquals(Selected, old);
        if (selected) Selected = @new;
        Change(changes with { Objects = @new is null ? [.. changes.Objects[..i], .. changes.Objects[(i + 1)..]] : [.. changes.Objects[..i], @new, .. changes.Objects[(i + 1)..]] }, what);
        if (selected && @new is null) _panel.Refresh();
    }

    internal void Add(PackObject thing, PackClear? instead = null)
    {
        var changes = Pack!.Changes;
        if (instead is not null) changes = changes with { Clear = [.. changes.Clear, instead] };
        Change(changes with { Objects = [.. changes.Objects, thing] });
    }

    internal void AddClear(PackClear clear) => Change(Pack!.Changes with { Clear = [.. Pack.Changes.Clear, clear] });

    /// <summary>Where the landscape looks different after a change.</summary>
    private IEnumerable<(Point, double)> Places(PackChanges before, PackChanges after)
    {
        var network = _route.World.Network;
        Point Local(double[] at) => PackLayer.ToLocal(network, at);
        foreach (var stroke in before.Ground.Except(after.Ground).Concat(after.Ground.Except(before.Ground)))
            yield return (Local(stroke.At), Math.Max(stroke.Radius, _route.World.Layered.Terrain.Cell));
        foreach (var clear in before.Clear.Except(after.Clear).Concat(after.Clear.Except(before.Clear))) yield return (Local(clear.At), clear.Radius);

        var (old, @new) = (new HashSet<PackObject>(before.Objects, ReferenceEqualityComparer.Instance), new HashSet<PackObject>(after.Objects, ReferenceEqualityComparer.Instance));
        foreach (var (thing, added) in before.Objects.Where(o => !@new.Contains(o)).Select(o => (o, false)).Concat(after.Objects.Where(o => !old.Contains(o)).Select(o => (o, true))))
        {
            // Roads are part of the landscape. Around everything else only the trees may have to go.
            if (ObjectCatalog.Find(thing.Kind) is not { } kind || kind.Id != "road" && kind.Clearance <= 0) continue;
            var points = thing.Places.Select(Local).ToList();
            var reach = Math.Max(kind.Number(thing, ObjectField.Width), kind.Number(thing, ObjectField.Depth)) / 2 + kind.Clearance;
            for (var i = 0; i < points.Count; i++)
            {
                var (a, b) = (points[i], points[Math.Min(i + 1, points.Count - 1)]);
                var (at, radius) = ((a + b) * 0.5, (b - a).Length / 2 + reach);
                if (kind.Id != "road" && added && !_route.Planting.Plants(at.X - radius, at.Z - radius, 2 * radius).Any()) continue;
                yield return (at, radius);
            }
        }
    }

    private void Finish(Task<NetworkView.Revision> done)
    {
        _revising = null;
        if (done.Exception is { } e) GD.PushError($"Editor: {e}");
        else _route.Show(done.Result);
        ShowSignals();
        Mark();
    }

    /// <summary>The signals as they are at the start of a run.</summary>
    private void ShowSignals()
    {
        var line = RouteLine.Between(_route.World.Graph);
        _signals = new Interlocking(line, _rules);
        _signals.Update(line.Origin, line.Destination);
        _signalView?.QueueFree();
        AddChild(_signalView = new SignalView(_signals, _rules, _route.World.Graph, _route.Platforms, Library.LoadStationStyles()));
    }

    // ---- Every frame

    public override void _Process(double delta)
    {
        Fly((float)delta);
        if ((_sinceChange += delta) > SaveAfter) Save();
        if (_painting) Paint(delta);
        if (_revising is { IsCompleted: true } done) Finish(done);
        if (_revising is null && (_changed.Count > 0 || _signalsChanged))
        {
            var (packs, places) = (_route.Packs.Select(v => v.Pack).ToList(), _changed.ToList());
            _changed.Clear();
            _signalsChanged = false;
            _revising = Task.Run(() => _route.Revise(packs, places));
        }
        _panel.Status(_revising is not null);
        Hover();
    }

    private bool IsTyping => GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit;

    private void Fly(float delta)
    {
        _camera.Basis = Basis.FromEuler(new Vector3(_pitch, _yaw, 0));
        if (IsTyping || Input.IsKeyPressed(Key.Ctrl)) return;
        float Axis(Key plus, Key minus) => (Input.IsKeyPressed(plus) ? 1 : 0) - (Input.IsKeyPressed(minus) ? 1 : 0);
        var move = _camera.Basis * new Vector3(Axis(Key.D, Key.A), 0, Axis(Key.S, Key.W)) + Vector3.Up * Axis(Key.E, Key.Q);
        if (move == Vector3.Zero) return;
        _camera.Position += move.Normalized() * _speed * (Input.IsKeyPressed(Key.Shift) ? 5 : 1) * delta;
        // Not into the ground.
        var floor = (float)_route.Heights.Ground(new(_camera.Position.X, _camera.Position.Z)) + 0.5f;
        if (_camera.Position.Y < floor) _camera.Position = _camera.Position with { Y = floor };
    }

    internal string? NearestStation()
    {
        var here = new Point(_camera.Position.X, _camera.Position.Z);
        return _route.World.Network.Stations.MinBy(s => (new Point(s.X, s.Z) - here).Length)?.Name;
    }

    /// <summary>Looks at a place from a little above.</summary>
    internal void GoTo(Point at)
    {
        _pitch = -0.35f;
        var ground = (float)_route.Heights.Ground(at);
        var back = Basis.FromEuler(new Vector3(0, _yaw, 0)) * Vector3.Back;
        _camera.Position = new Vector3((float)at.X, ground + 18, (float)at.Z) + back * 45;
    }

    // ---- What is under the mouse

    private (Vector3 From, Vector3 Direction) MouseRay()
    {
        var mouse = _mouse;
        return (_camera.ProjectRayOrigin(mouse), _camera.ProjectRayNormal(mouse));
    }

    private Hit? Cast(PackObject? except = null)
    {
        var (from, direction) = MouseRay();
        Hit? best = Ground(from, direction) is { } far ? new Hit(from + direction * far, far) : null;
        void Better(float distance, Func<Hit> hit)
        {
            if (best is not { } known || distance < known.Distance) best = hit();
        }
        foreach (var piece in _route.Platforms)
        {
            var height = StationView.SurfaceHeight(piece.Platform, StationStyle.For(piece.Platform.Country, _panel.Styles));
            for (var i = 1; i < piece.Cuts.Count; i++)
            {
                var (a, b) = (piece.Cuts[i - 1], piece.Cuts[i]);
                Vector3 Left(PlatformCut c) => new((float)c.Left.X, (float)(c.LeftHeight + height), (float)c.Left.Z);
                Vector3 Right(PlatformCut c) => new((float)c.Right.X, (float)(c.RightHeight + height), (float)c.Right.Z);
                if ((Meets(from, direction, Left(a), Right(a), Right(b)) ?? Meets(from, direction, Left(a), Right(b), Left(b))) is { } t)
                    Better(t, () => new Hit(from + direction * t, t, Platform: piece));
            }
        }
        foreach (var view in _route.Packs)
            foreach (var (thing, made) in view.Things)
            {
                if (ReferenceEquals(thing, except)) continue;
                var (origin, pick) = (from - made.Node.Position, made.Pick);
                var toBall = made.Ball.Centre - origin;
                if ((toBall - direction * Math.Max(0, toBall.Dot(direction))).Length() > made.Ball.Radius) continue;
                for (var i = 0; i < pick.Indices.Length; i += 3)
                    if (Meets(origin, direction, pick.Vertices[pick.Indices[i]], pick.Vertices[pick.Indices[i + 1]], pick.Vertices[pick.Indices[i + 2]]) is { } t)
                        Better(t, () => new Hit(from + direction * t, t, thing, view));
            }
        return best;
    }

    /// <summary>How far along a ray the ground is.</summary>
    private float? Ground(Vector3 from, Vector3 direction)
    {
        double Above(float t)
        {
            var p = from + direction * t;
            return p.Y - _route.Heights.Ground(new(p.X, p.Z));
        }
        var (last, step) = (0f, 0f);
        for (var t = 0f; t < Farthest; t += step)
        {
            var above = Above(t);
            if (above <= 0 && t > 0)
            {
                for (var i = 0; i < 14; i++)
                {
                    var middle = (last + t) / 2;
                    if (Above(middle) > 0) last = middle;
                    else t = middle;
                }
                return t;
            }
            last = t;
            step = Math.Clamp((float)above * 0.4f, 0.4f, 25);
        }
        return null;
    }

    /// <summary>How far along a ray a triangle is (Möller and Trumbore).</summary>
    private static float? Meets(Vector3 from, Vector3 direction, Vector3 a, Vector3 b, Vector3 c)
    {
        var (ab, ac) = (b - a, c - a);
        var p = direction.Cross(ac);
        var determinant = ab.Dot(p);
        if (Math.Abs(determinant) < 1e-9f) return null;
        var s = (from - a) / determinant;
        var u = s.Dot(p);
        if (u is < 0 or > 1) return null;
        var q = s.Cross(ab);
        var v = direction.Dot(q);
        if (v < 0 || u + v > 1) return null;
        return ac.Dot(q) is var t && t > 0.01f && t < Farthest ? t : null;
    }

    private (Building Building, float Distance)? CastBuilding(float nearerThan)
    {
        var (from, direction) = MouseRay();
        (Building, float)? best = null;
        var seen = new HashSet<Building>();
        const float step = 60;
        for (var along = 0f; along < Math.Min(nearerThan, 1500); along += step)
        {
            var near = from + direction * along;
            foreach (var building in _route.Planting.Buildings(near.X - step, near.Z - step, 2 * step))
            {
                if (!seen.Add(building)) continue;
                // In the building's own directions it is a plain box.
                var turn = new Basis(Vector3.Up, (float)building.Turn);
                var ground = (float)_route.Heights.Ground(new(building.X, building.Z));
                var (origin, ray) = (turn * (from - new Vector3((float)building.X, ground, (float)building.Z)), turn * direction);
                var (low, high) = (new Vector3((float)-building.Width / 2, -2, (float)-building.Depth / 2), new Vector3((float)building.Width / 2, (float)(building.Height + building.Roof), (float)building.Depth / 2));
                var (enter, leave) = (0f, nearerThan);
                for (var axis = 0; axis < 3; axis++)
                {
                    if (Math.Abs(ray[axis]) < 1e-7f)
                    {
                        if (origin[axis] < low[axis] || origin[axis] > high[axis]) leave = -1;
                        continue;
                    }
                    var (t1, t2) = ((low[axis] - origin[axis]) / ray[axis], (high[axis] - origin[axis]) / ray[axis]);
                    (enter, leave) = (Math.Max(enter, Math.Min(t1, t2)), Math.Min(leave, Math.Max(t1, t2)));
                }
                if (enter < leave && (best is not { } known || enter < known.Item2)) best = (building, enter);
            }
        }
        return best;
    }

    private (Signal Signal, float Distance)? CastSignal(float nearerThan)
    {
        var (from, direction) = MouseRay();
        (Signal, float)? best = null;
        foreach (var signal in _signals.Signals)
        {
            var foot = new Vector3((float)signal.Mast.X, (float)signal.Height, (float)signal.Mast.Z);
            // Up the mast in small steps; the heads are half a metre wide.
            for (var up = 0.3f; up < 9; up += 0.4f)
            {
                var to = foot + Vector3.Up * up - from;
                var along = to.Dot(direction);
                if (along < 0 || along > nearerThan + 1 || (to - direction * along).Length() > 0.45f) continue;
                if (best is not { } known || along < known.Item2) best = (signal, along);
                break;
            }
        }
        return best;
    }

    // ---- Marks

    private static readonly StandardMaterial3D Glow = new()
    {
        AlbedoColor = new Color(1, 0.75f, 0.1f, 0.35f),
        Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
    };
    private static readonly StandardMaterial3D Knob = new() { AlbedoColor = new Color(1, 0.6f, 0), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, NoDepthTest = true };
    private static readonly StandardMaterial3D Line = new() { AlbedoColor = new Color(1, 0.85f, 0.2f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, NoDepthTest = true };

    private Node3D? _glowing;

    private static void Shine(Node node, Material? material)
    {
        if (node is MeshInstance3D mesh) mesh.MaterialOverlay = material;
        foreach (var child in node.GetChildren()) Shine(child, material);
    }

    /// <summary>Shows what is selected.</summary>
    private void Mark()
    {
        foreach (var mark in _marks.GetChildren()) mark.QueueFree();
        if (_glowing is not null && IsInstanceValid(_glowing)) Shine(_glowing, null);
        _glowing = null;
        if (Selected is { } thing)
        {
            if (_view?.Find(thing) is { } shown)
            {
                _glowing = shown.Node;
                Shine(_glowing, Glow);
            }
            foreach (var at in Handles(thing)) _marks.AddChild(Ball(at));
            if (thing.Kind == ObjectCatalog.Signal) MarkBox(Handles(thing).First(), new Vector3(7, 8, 1), thing.Turn);
        }
        else if (Found is Building b)
            MarkBox(new Vector3((float)b.X, (float)_route.Heights.Ground(new(b.X, b.Z)), (float)b.Z), new Vector3((float)b.Width, (float)(b.Height + b.Roof), (float)b.Depth) * 1.02f, Mathf.RadToDeg(b.Turn));
        else if (Found is Signal s)
            MarkBox(new Vector3((float)s.Mast.X, (float)s.Height, (float)s.Mast.Z), new Vector3(1.2f, 7, 1.2f), 0);
        else if (Found is PlatformPiece p)
            foreach (var cut in p.Cuts) _marks.AddChild(Ball(new Vector3((float)cut.Middle.X, (float)cut.LeftHeight + 1, (float)cut.Middle.Z)));
    }

    private void MarkBox(Vector3 foot, Vector3 size, double turn) => _marks.AddChild(new MeshInstance3D
    {
        Mesh = new BoxMesh { Size = size, Material = Glow },
        Transform = new Transform3D(new Basis(Vector3.Up, -Mathf.DegToRad((float)turn)), foot + Vector3.Up * size.Y / 2),
        CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
    });

    private static MeshInstance3D Ball(Vector3 at) => new()
    {
        Mesh = new SphereMesh { Radius = 0.25f, Height = 0.5f, RadialSegments = 12, Rings = 6, Material = Knob },
        Position = at,
        CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
    };

    /// <summary>The places of a thing in the scene: where it stands, or its corners.</summary>
    private IEnumerable<Vector3> Handles(PackObject thing)
    {
        foreach (var place in thing.Places)
        {
            var at = PackLayer.ToLocal(_route.World.Network, place);
            var height = (thing.On == HeightBase.Rails || thing.Kind == ObjectCatalog.Signal ? _route.Heights.Rails(at) : _route.Heights.Ground(at)) + thing.Up;
            yield return new((float)at.X, (float)height, (float)at.Z);
        }
    }

    /// <summary>The preview of what a click would do.</summary>
    private void Hover()
    {
        _ghost?.QueueFree();
        _ghost = null;
        ((ImmediateMesh)_ring.Mesh).ClearSurfaces();
        if (Pack is null || GetViewport().GuiGetHoveredControl() is not null || Input.IsMouseButtonPressed(MouseButton.Right)) return;
        if (Current is Tool.Ground or Tool.Clear)
        {
            if (Cast() is not { } hit) return;
            var mesh = (ImmediateMesh)_ring.Mesh;
            mesh.SurfaceBegin(Mesh.PrimitiveType.LineStrip, Line);
            for (var i = 0; i <= 64; i++)
            {
                var at = new Point(hit.At.X + Radius * Math.Cos(Math.Tau * i / 64), hit.At.Z + Radius * Math.Sin(Math.Tau * i / 64));
                mesh.SurfaceAddVertex(new((float)at.X, (float)_route.Heights.Ground(at) + 0.3f, (float)at.Z));
            }
            mesh.SurfaceEnd();
        }
        else if (Current == Tool.Place && Template is not null && Cast() is { } target && Compose(target, preview: true) is { } thing)
        {
            _ghost = new Node3D();
            AddChild(_ghost);
            foreach (var at in Handles(thing)) _ghost.AddChild(Ball(at));
            if (thing.Kind == "road") thing = thing with { Kind = "wall", Height = 0.1, Surface = null, On = HeightBase.Ground, Up = 0.1 };
            if (_view!.Preview(thing, _route) is not { } made) return;
            Shine(made.Node, Glow);
            _ghost.AddChild(made.Node);
        }
    }

    // ---- Tools

    internal void Choose(Tool tool)
    {
        (Current, Selected, Found) = (tool, null, null);
        _course.Clear();
        (_painting, _dragging) = (false, false);
        Mark();
        _panel.Refresh();
    }

    internal void Select(PackObject? thing)
    {
        (Selected, Found) = (thing, null);
        Mark();
        _panel.Refresh();
    }

    /// <summary>Chooses what the next clicks place.</summary>
    internal void Take(PackObject template)
    {
        if (template.Kind != Template?.Kind) (_extraTurn, FollowTrack) = (0, template.Kind is not ("road" or "hedge"));
        Template = template;
        _course.Clear();
    }

    /// <summary>What the height of a thing refers to if it is put on something.</summary>
    private (HeightBase On, double Up) BaseOf(Hit hit)
    {
        var at = new Point(hit.At.X, hit.At.Z);
        if (hit.Thing is null && hit.Platform is null) return (HeightBase.Ground, 0);
        return _route.Heights.NearestTrack(at) is { Distance: < 30 }
            ? (HeightBase.Rails, Math.Round(hit.At.Y - _route.Heights.Rails(at), 2))
            : (HeightBase.Ground, Math.Round(hit.At.Y - _route.Heights.Ground(at), 2));
    }

    /// <summary>The thing that a click makes, or null if it needs more of them.</summary>
    private PackObject? Compose(Hit hit, bool preview)
    {
        var (thing, kind, network) = (Template!, ObjectCatalog.Find(Template!.Kind)!, _route.World.Network);
        var at = new Point(hit.At.X, hit.At.Z);
        double[] Geo(Point p) => PackLayer.ToGeo(network, p);
        if (kind.Shape == ObjectShape.Point)
        {
            var track = _route.Heights.NearestTrack(at);
            if (kind.Id == ObjectCatalog.Signal)
            {
                // On the track, in the direction in which the camera looks.
                if (_route.World.Graph.Nearest(at) is not { } point || track is not { } beside) return null;
                var (look, along) = (-_camera.Basis.Z, beside.Direction);
                if (look.X * along.X + look.Z * along.Z < 0) along *= -1;
                return thing with { At = Geo(_route.World.Graph[point]), Turn = Turned(Mathf.RadToDeg(Math.Atan2(along.X, -along.Z)) + _extraTurn) };
            }
            var turn = _extraTurn;
            if (track is { Distance: < 30 } near)
            {
                // Along the track with the front towards it.
                turn += Mathf.RadToDeg(Math.Atan2(near.Direction.Z, near.Direction.X));
                var toTrack = _route.World.Graph.Nearest(at) is { } next ? _route.World.Graph[next] - at : new Point(0, 0);
                var (sin, cos) = Math.SinCos(Mathf.DegToRad(turn - _extraTurn));
                if (-sin * toTrack.X + cos * toTrack.Z < 0) turn += 180;
            }
            var (on, up) = BaseOf(hit);
            return thing with { At = Geo(at), On = on, Up = Math.Round(up + thing.Up, 2), Turn = Turned(turn) };
        }

        var points = _course.ToList();
        if (preview) points.Add(at);
        if (points.Count == 0) return null;
        var start = _courseStart ?? hit;
        if (kind.Shape == ObjectShape.Line && points.Count == 2 && FollowTrack && Beside(kind, thing, points[0], points[1]) is { } line) points = line;
        if (points.Count > 1 && (points[^1] - points[^2]).Length < 0.05) points.RemoveAt(points.Count - 1);
        // Platforms and their roofs always go by the rails.
        var (@base, above) = kind.Id is "platform" or "canopy" ? (HeightBase.Rails, 0.0) : BaseOf(start);
        thing = thing with { Points = points.Select(Geo).ToArray(), On = @base, Up = Math.Round(above + thing.Up, 2) };
        return points.Count >= (kind.Shape == ObjectShape.Area ? 3 : 2) || preview ? thing : null;
    }

    private List<Point>? Beside(ObjectKind kind, PackObject thing, Point from, Point to)
    {
        double? distance = null;
        if (kind.Id == "platform" && _route.Heights.NearestTrack(from) is { } track)
        {
            // An edge that is nearly at the track goes exactly to where platforms end.
            var edge = PlatformLayout.EdgeDistance + kind.Number(thing, ObjectField.Width) / 2;
            if (track.Distance < edge + 2.5) distance = edge;
        }
        return TrackFollower.Beside(_route.World.Graph, from, to, distance);
    }

    private static double Turned(double degrees) => Math.Round((degrees % 360 + 360) % 360, 1);

    private void Click()
    {
        if (Pack is null) return;
        switch (Current)
        {
            case Tool.Select: SelectAtMouse(); break;
            case Tool.Place when Template is not null && Cast() is { } hit: Place(hit); break;
            case Tool.Ground when Cast() is { } hit:
                (_painting, _lastEdit, _sinceStroke) = (true, default, double.PositiveInfinity);
                _lastStroke = new(double.NegativeInfinity, 0);
                _strokeHeight = _route.Shaper.Ground(hit.At.X, hit.At.Z) + _route.World.Network.OriginHeight;
                break;
            case Tool.Clear when Cast() is { } hit:
                var at = PackLayer.ToGeo(_route.World.Network, new(hit.At.X, hit.At.Z));
                if (Clears is { } what) AddClear(new(what, at, Math.Round(Radius, 1)));
                else BringBack(new(hit.At.X, hit.At.Z));
                break;
        }
    }

    /// <summary>Takes back the clearings and strokes around a place.</summary>
    private void BringBack(Point at)
    {
        bool Outside(double[] place, double reach) => (PackLayer.ToLocal(_route.World.Network, place) - at).Length > reach;
        var changes = Pack!.Changes;
        var next = changes with { Clear = changes.Clear.Where(c => Outside(c.At, c.Radius + Radius)).ToArray(), Ground = changes.Ground.Where(g => Outside(g.At, Radius)).ToArray() };
        if (next.Clear.Length != changes.Clear.Length || next.Ground.Length != changes.Ground.Length) Change(next);
    }

    private void Place(Hit hit)
    {
        var kind = ObjectCatalog.Find(Template!.Kind)!;
        if (kind.File is not null && Template.File is null)
        {
            _panel.Say("Choose a file first.");
            return;
        }
        if (kind.Shape != ObjectShape.Point)
        {
            if (_course.Count == 0) _courseStart = hit;
            _course.Add(new(hit.At.X, hit.At.Z));
            // Beside a track two clicks are enough.
            if (kind.Shape == ObjectShape.Line && _course.Count == 2 && FollowTrack && Beside(kind, Template, _course[0], _course[1]) is not null) FinishCourse();
            return;
        }
        if (Compose(hit, preview: false) is { } thing) Add(thing);
        else _panel.Say("That has to be on a track.");
    }

    private void FinishCourse()
    {
        if (_course.Count > 0 && _courseStart is { } start && Compose(start, preview: false) is { } thing) Add(thing);
        _course.Clear();
        _courseStart = null;
    }

    private void SelectAtMouse()
    {
        var mouse = _mouse;
        (_pressedAt, _dragged) = (mouse, false);
        if (Selected is { Points: not null } line)
        {
            // The corners of the selected line come first.
            var nearest = Handles(line).Select((at, i) => (Index: i, Distance: _camera.IsPositionBehind(at) ? float.MaxValue : _camera.UnprojectPosition(at).DistanceTo(mouse))).MinBy(h => h.Distance);
            if (nearest.Distance < HandleReach)
            {
                (_handle, _dragging) = (nearest.Index, true);
                return;
            }
        }
        _handle = -1;
        var hit = Cast();
        var limit = hit?.Distance ?? Farthest;
        if (CastSignal(limit) is var (signal, _))
        {
            var own = Pack!.Changes.Objects.FirstOrDefault(o => o.Kind == ObjectCatalog.Signal && PackLayer.SignalId(o) == signal.Data.Id);
            _dragging = own is not null && ReferenceEquals(own, Selected);
            if (own is not null) Select(own);
            else Meet(signal);
            return;
        }
        if (hit is { Thing: { } thing })
        {
            if (hit.Value.Source == _view)
            {
                // Only what is selected already moves, so that nothing is shifted by accident.
                _dragging = ReferenceEquals(thing, Selected);
                if (!_dragging) Select(thing);
            }
            else Meet(hit.Value.Source!);
            return;
        }
        if (CastBuilding(limit) is var (building, _)) Meet(building);
        else if (hit is { Platform: { } platform }) Meet(platform);
        else Select(null);
    }

    private void Meet(object found)
    {
        (Selected, Found) = (null, found);
        Mark();
        _panel.Refresh();
    }

    private void Drag()
    {
        if (Selected is not { } thing || !_dragged && _mouse.DistanceTo(_pressedAt) < 4) return;
        if (!_dragged) _lastEdit = default;
        _dragged = true;
        if (Cast(except: thing) is not { } hit) return;
        var at = new Point(hit.At.X, hit.At.Z);
        double[] Geo(Point p) => PackLayer.ToGeo(_route.World.Network, p);
        if (_handle >= 0) Replace(thing, thing with { Points = thing.Points!.Select((p, i) => i == _handle ? Geo(at) : p).ToArray() }, "drag");
        else if (thing.Points is { } points)
        {
            // The whole line goes along with the place where the mouse took it.
            var places = points.Select(p => PackLayer.ToLocal(_route.World.Network, p)).ToList();
            _grip ??= places[0] - at;
            var shift = at + _grip.Value - places[0];
            Replace(thing, thing with { Points = places.Select(p => Geo(p + shift)).ToArray() }, "drag");
        }
        else if (thing.Kind == ObjectCatalog.Signal)
        {
            if (_route.World.Graph.Nearest(at) is { } point) Replace(thing, thing with { At = Geo(_route.World.Graph[point]) }, "drag");
        }
        else
        {
            var (on, up) = BaseOf(hit);
            Replace(thing, thing with { At = Geo(at), On = on, Up = up }, "drag");
        }
    }

    private Point? _grip;

    private void Paint(double delta)
    {
        if (Pack is null || Cast() is not { } hit) return;
        _sinceStroke += delta;
        var at = new Point(hit.At.X, hit.At.Z);
        var changes = Pack.Changes;
        var place = PackLayer.ToGeo(_route.World.Network, at);
        var radius = Math.Round(Radius, 1);
        if (Shape is Brush.Raise or Brush.Lower)
        {
            // It grows as long as the button is held.
            if (_sinceStroke < 0.1) return;
            var amount = (Shape == Brush.Raise ? 1 : -1) * Strength * 3 * Math.Min(double.IsFinite(_sinceStroke) ? _sinceStroke : 0.1, 0.2);
            _sinceStroke = 0;
            var last = changes.Ground.LastOrDefault();
            if (last is { Tool: GroundTool.Raise } && last.Radius == radius && Math.Sign(last.Amount) == Math.Sign(amount) && (at - _lastStroke).Length < radius * 0.15 && Math.Abs(last.Amount) < 100)
                Change(changes with { Ground = [.. changes.Ground[..^1], last with { Amount = Math.Round(last.Amount + amount, 3) }] }, "paint");
            else
            {
                _lastStroke = at;
                Change(changes with { Ground = [.. changes.Ground, new(GroundTool.Raise, place, radius, Math.Round(amount, 3))] }, "paint");
            }
            return;
        }
        if ((at - _lastStroke).Length < radius * 0.3) return;
        _lastStroke = at;
        var height = Math.Round(_strokeHeight, 2);
        Change(changes with
        {
            Ground = [.. changes.Ground, Shape switch
            {
                Brush.Level => new(GroundTool.Level, place, radius, height),
                Brush.Smooth => new(GroundTool.Smooth, place, radius),
                Brush.Water => new(GroundTool.Water, place, radius, height),
                _ => new(GroundTool.Cover, place, radius, Cover: Cover),
            }],
        }, "paint");
    }

    // ---- Mouse and keys

    public override void _Input(InputEvent input)
    {
        if (input is InputEventMouse mouse) _mouse = mouse.Position;
    }

    public override void _UnhandledInput(InputEvent input)
    {
        switch (input)
        {
            case InputEventMouseMotion motion when (motion.ButtonMask & MouseButtonMask.Right) != 0:
                _yaw -= motion.Relative.X * 0.004f;
                _pitch = Mathf.Clamp(_pitch - motion.Relative.Y * 0.004f, -1.55f, 1.55f);
                break;
            case InputEventMouseMotion when _dragging:
                Drag();
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Left } button:
                GetViewport().GuiReleaseFocus();
                if (button is { Pressed: true, DoubleClick: true } && Current == Tool.Place && _course.Count > 0) FinishCourse();
                else if (button.Pressed) Click();
                else
                {
                    if (_dragged) _panel.Refresh();
                    (_dragging, _dragged, _painting, _handle, _grip) = (false, false, false, -1, null);
                }
                break;
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } wheel:
                var up = wheel.ButtonIndex == MouseButton.WheelUp;
                if (wheel.CtrlPressed || Current is Tool.Ground or Tool.Clear && wheel.AltPressed)
                {
                    Radius = Math.Clamp(Radius * (up ? 1.15 : 1 / 1.15), 2, 200);
                    _panel.Refresh();
                }
                else _camera.Position += -_camera.Basis.Z * _speed * (up ? 0.4f : -0.4f);
                break;
            case InputEventKey { Pressed: true } key:
                if (Press(key)) GetViewport().SetInputAsHandled();
                break;
        }
    }

    private bool Press(InputEventKey key)
    {
        if (key.CtrlPressed || key.MetaPressed)
        {
            switch (key.Keycode)
            {
                case Key.Z when key.ShiftPressed: Redo(); return true;
                case Key.Z: Undo(); return true;
                case Key.Y: Redo(); return true;
                case Key.D: Duplicate(); return true;
            }
            return false;
        }
        switch (key.Keycode)
        {
            case Key.Delete or Key.Backspace when Selected is { } thing: Replace(thing, null); break;
            case Key.R: Turn(key.ShiftPressed ? -15 : 15); break;
            case Key.T: Turn(key.ShiftPressed ? -1 : 1); break;
            case Key.Pageup: Lift(0.1); break;
            case Key.Pagedown: Lift(-0.1); break;
            case Key.Enter or Key.KpEnter: FinishCourse(); break;
            case Key.Key1: Choose(Tool.Select); break;
            case Key.Key2: Choose(Tool.Place); break;
            case Key.Key3: Choose(Tool.Ground); break;
            case Key.Key4: Choose(Tool.Clear); break;
            case Key.Plus or Key.KpAdd: _speed = Math.Min(_speed * 1.3f, 200); break;
            case Key.Minus or Key.KpSubtract: _speed = Math.Max(_speed / 1.3f, 2); break;
            case Key.Escape when _course.Count > 0: _course.Clear(); break;
            case Key.Escape when Current != Tool.Select || Selected is not null || Found is not null: Choose(Tool.Select); break;
            default: return false;
        }
        return true;
    }

    private void Turn(double degrees)
    {
        if (Current == Tool.Place)
        {
            // A signal can only look the other way.
            _extraTurn += Template?.Kind == ObjectCatalog.Signal ? 180 : degrees;
            return;
        }
        if (Selected is not { At: not null } thing) return;
        Replace(thing, thing with { Turn = Turned(thing.Turn + (thing.Kind == ObjectCatalog.Signal ? 180 : degrees)) }, "turn");
        _panel.Refresh();
    }

    private void Lift(double metres)
    {
        if (Selected is not { } thing || ObjectCatalog.Find(thing.Kind)?.Numbers.FirstOrDefault(n => n.Field == ObjectField.Up) is not { } limits) return;
        Replace(thing, thing with { Up = Math.Round(Math.Clamp(thing.Up + metres, limits.Min, limits.Max), 2) }, "lift");
        _panel.Refresh();
    }

    internal void Duplicate()
    {
        if (Selected is not { } thing) return;
        // A little to the side, so that both can be seen.
        double[] Beside(double[] place) => PackLayer.ToGeo(_route.World.Network, PackLayer.ToLocal(_route.World.Network, place) + new Point(3, 3));
        var copy = thing with { At = thing.At is null ? null : Beside(thing.At), Points = thing.Points?.Select(Beside).ToArray() };
        Add(copy);
        Select(copy);
    }

    // ---- Things from the map

    /// <summary>Puts an own building in the place of one from the map, so that it can be changed.</summary>
    internal void Adopt(Building building)
    {
        var at = PackLayer.ToGeo(_route.World.Network, new(building.X, building.Z));
        static double Within(double value, double min, double max) => Math.Round(Math.Clamp(value, min, max), 1);
        var own = new PackObject
        {
            Kind = "building",
            At = at,
            Turn = Turned(building.Turn * 180 / Math.PI),
            Width = Within(building.Width, 1, 200),
            Depth = Within(building.Depth, 1, 200),
            Height = Within(building.Height, 0.05, 150),
            Roof = Within(building.Roof, 0, 60),
        };
        Add(own, new PackClear(ClearKind.Buildings, at, 2));
        Select(own);
    }

    /// <summary>The same for a platform. It gets the same width everywhere.</summary>
    internal void Adopt(PlatformPiece piece)
    {
        var width = piece.Cuts.Average(c => c.Width);
        var own = new PackObject
        {
            Kind = "platform",
            Points = piece.Cuts.Where((_, i) => i % 2 == 0 || i == piece.Cuts.Count - 1).Select(c => PackLayer.ToGeo(_route.World.Network, c.Middle)).ToArray(),
            On = HeightBase.Rails,
            Up = Math.Round(StationView.SurfaceHeight(piece.Platform, StationStyle.For(piece.Platform.Country, _panel.Styles)), 2),
            Width = Math.Round(Math.Clamp(width, 1, 30), 1),
        };
        Add(own, ClearOf(piece));
        Select(own);
    }

    internal PackClear ClearOf(PlatformPiece piece) =>
        new(ClearKind.Platforms, PackLayer.ToGeo(_route.World.Network, piece.Cuts[piece.Cuts.Count / 2].Middle), 5);

    internal void RemoveFound()
    {
        switch (Found)
        {
            case Building building: AddClear(new(ClearKind.Buildings, PackLayer.ToGeo(_route.World.Network, new(building.X, building.Z)), 2)); break;
            case PlatformPiece piece: AddClear(ClearOf(piece)); break;
            case Signal signal: Correct(signal, new() { Remove = true }); break;
        }
        Select(null);
    }

    /// <summary>Corrects a signal from the map.</summary>
    internal void Correct(Signal signal, SignalOverride correction)
    {
        var changes = Pack!.Changes;
        Change(changes with { Signals = new(changes.Signals) { [$"osm:node/{signal.Data.Id}"] = correction } });
    }
}
