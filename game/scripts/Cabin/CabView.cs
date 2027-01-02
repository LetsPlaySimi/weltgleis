using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using Weltgleis.Core.Cabin;
using Weltgleis.Core.Timetables;
using Weltgleis.Game.Touch;

namespace Weltgleis.Game.Cabin;

/// <summary>
/// Brings the parts of a cab to life: moves them with their values, lights lamps, draws screens, and lets the driver use
/// all of it with the mouse or with fingers. It knows nothing about trains; everything goes through the <see cref="Cab"/>.
/// </summary>
public partial class CabView : Node3D
{
    private const double ScreenRate = 1.0 / 15; // s between two pictures of a screen
    private const double WheelStep = 0.05;      // share of the way of a lever for each notch of the mouse wheel

    /// <summary>A part that moves: its place at rest, and what its position is now.</summary>
    private sealed record Mover(Node3D Node, Transform3D Rest, Motion? Turn, Motion? Slide, Func<double> Value);

    /// <summary>What the mouse can point at. Either a control, a screen, or something that is opened by a click.</summary>
    private sealed record Target(MeshInstance3D Mesh, TriangleMesh Shape, Cab.Control? Control, Mover? Mover, ScreenView? Screen, Opening? Opening = null);

    /// <param name="Name">Appears beside the mouse.</param>
    private sealed record Opening(string Name, Action Open);

    private sealed record Hit(Target Target, Vector3 Local, Vector3 Global);

    private readonly Cab _cab;
    private readonly List<Mover> _movers = [];
    private readonly List<Target> _targets = [];
    private readonly List<ScreenView> _screens = [];
    private readonly List<(Cab.Lamp Lamp, StandardMaterial3D Material)> _lamps = [];
    private readonly Label _hint = new() { Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Node3D _parts;
    private double _sinceScreens = ScreenRate;
    // What the mouse holds, or each of the fingers.
    private readonly List<Grip> _grips = [];
    private bool _active;

    /// <param name="parts">The node with all parts of this cab below it.</param>
    public CabView(Cab cab, Node3D parts, IReadOnlyDictionary<string, Texture2D> pictures)
    {
        (_cab, _parts) = (cab, parts);
        var nodes = parts.FindChildren("*", "", recursive: true, owned: false).OfType<Node3D>().ToList();
        Node3D? Find(string part)
        {
            var node = nodes.FirstOrDefault(n => CabDefinition.IsPart(n.Name, part));
            if (node is null) GD.PushWarning($"The cab has no part called {part}.");
            return node;
        }

        Eye = Find(cab.Definition.Eye);
        Mover? Move(Node3D? node, Motion? turn, Motion? slide, Func<double> value)
        {
            if (node is null) return null;
            var mover = new Mover(node, node.Transform, turn, slide, value);
            if (turn is not null || slide is not null) _movers.Add(mover);
            return mover;
        }
        foreach (var control in cab.Controls)
            if (Find(control.Definition.Part) is { } node)
            {
                var mover = Move(node, control.Definition.Turn, control.Definition.Slide, () => control.Value);
                foreach (var mesh in Meshes(node)) _targets.Add(new(mesh, mesh.Mesh.GenerateTriangleMesh(), control, mover, null));
            }
        foreach (var gauge in cab.Gauges) Move(Find(gauge.Definition.Part), gauge.Definition.Turn, gauge.Definition.Slide, gauge.Value);
        foreach (var lamp in cab.Lamps)
        {
            if (Find(lamp.Definition.Part) is not { } node) continue;
            var colour = Color.FromHtml(lamp.Definition.Colour);
            var material = new StandardMaterial3D { AlbedoColor = colour.Darkened(0.75f), Roughness = 0.4f, EmissionEnabled = true, Emission = colour, EmissionEnergyMultiplier = 0 };
            foreach (var mesh in Meshes(node)) mesh.MaterialOverride = material;
            _lamps.Add((lamp, material));
        }
        foreach (var screen in cab.Screens)
        {
            if (Find(screen.Definition.Part) is not { } node) continue;
            var view = new ScreenView(screen, pictures);
            AddChild(view);
            _screens.Add(view);
            foreach (var mesh in Meshes(node))
            {
                // Shines by itself, whatever the light in the cab is.
                var material = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/screen.gdshader") };
                material.SetShaderParameter("picture", view.GetTexture());
                mesh.MaterialOverride = material;
                _targets.Add(new(mesh, mesh.Mesh.GenerateTriangleMesh(), null, null, view));
            }
        }
        foreach (var problem in cab.Problems) GD.PushWarning($"Cab: {problem}");

        var layer = new CanvasLayer { Layer = 5 };
        AddChild(layer);
        _hint.AddThemeStyleboxOverride("normal", new StyleBoxFlat { BgColor = new Color(0.05f, 0.06f, 0.08f, 0.85f), ContentMarginLeft = 8, ContentMarginRight = 8, ContentMarginTop = 4, ContentMarginBottom = 4 });
        // Like its back, whichever look the menus have.
        _hint.AddThemeColorOverride("font_color", Colors.White);
        layer.AddChild(_hint);
    }

    /// <summary>At the eyes of the driver, or null if the model does not say.</summary>
    public Node3D? Eye { get; }

    public bool HasKey => _cab.Controls.Any(c => c.Definition.Variable == "cab.key");

    /// <summary>Whether something lies over the whole picture, such as the map. Then nothing in the cab can be pointed at.</summary>
    public bool IsCovered { get; set; }

    /// <summary>Whether the driver sits in it. Otherwise nothing moves and nothing can be used.</summary>
    public bool Active
    {
        get => _active;
        set
        {
            _active = value;
            if (value) return;
            foreach (var grip in _grips.ToList()) grip.LetGo();
            _hint.Visible = false;
            Input.SetDefaultCursorShape();
        }
    }

    /// <summary>Puts a tablet with the timetable on the desk, if the cab has a place for it.</summary>
    /// <param name="open">Called when the driver clicks or taps on it.</param>
    public void PlaceTablet(Journey journey, string name, Action open)
    {
        if (_cab.Definition.Tablet is not { } place) return;
        var tablet = new TabletView(place, journey);
        _parts.AddChild(tablet);
        _targets.Add(new(tablet.Screen, tablet.Screen.Mesh.GenerateTriangleMesh(), null, null, null, new(name, open)));
    }

    private static IEnumerable<MeshInstance3D> Meshes(Node node) =>
        node.GetChildren().SelectMany(Meshes).Concat(node is MeshInstance3D { Mesh: not null } mesh ? [mesh] : []);

    // The axes as Blender shows them, in those of glTF.
    private static Vector3 Direction(Axis axis) => axis switch { Axis.X => Vector3.Right, Axis.Y => Vector3.Forward, _ => Vector3.Up };

    private static Transform3D PlaceOf(Mover mover, double value)
    {
        var place = mover.Rest;
        if (mover.Slide is { } slide) place = place.TranslatedLocal(Direction(slide.Axis) * (float)slide.At(value));
        if (mover.Turn is { } turn) place = place.RotatedLocal(Direction(turn.Axis), Mathf.DegToRad((float)turn.At(value)));
        return place;
    }

    public void Update(double delta)
    {
        if (!Active) return;
        foreach (var mover in _movers) mover.Node.Transform = PlaceOf(mover, mover.Value());
        var dark = Time.GetTicksMsec() % 1000 >= 500;
        foreach (var (lamp, material) in _lamps) material.EmissionEnergyMultiplier = lamp.Definition.Blink && dark ? 0 : 2 * (float)Math.Clamp(lamp.On(), 0, 1);
        if ((_sinceScreens += delta) < ScreenRate) return;
        _sinceScreens = 0;
        foreach (var screen in _screens) screen.Redraw();
        ShowHint();
    }

    // ---- The mouse and fingers

    private Hit? At(Vector2 mouse)
    {
        if (GetViewport().GetCamera3D() is not { } camera) return null;
        var (from, towards) = (camera.ProjectRayOrigin(mouse), camera.ProjectRayNormal(mouse));
        Hit? nearest = null;
        foreach (var target in _targets)
        {
            var place = target.Mesh.GlobalTransform;
            var inside = place.AffineInverse();
            var hit = target.Shape.IntersectRay(inside * from, (inside.Basis * towards).Normalized());
            if (hit.Count == 0) continue;
            var local = hit["position"].AsVector3();
            var global = place * local;
            if (nearest is null || global.DistanceSquaredTo(from) < nearest.Global.DistanceSquaredTo(from)) nearest = new(target, local, global);
        }
        return nearest;
    }

    /// <summary>What a finger means. It is thicker than the small things in a cab, so what is close by counts as well.</summary>
    private Hit? Near(Vector2 finger)
    {
        static bool CanUse(Hit? hit) => hit is { Target.Control: not null } or { Target.Opening: not null } || hit is { Target.Screen: { } screen } && PixelAt(hit) is { } pixel && screen.Screen.ButtonAt(pixel.X, pixel.Y) is not null;
        if (At(finger) is var hit && CanUse(hit)) return hit;
        foreach (var distance in new[] { 10, 20 })
            for (var i = 0; i < 8; i++)
                if (At(finger + Vector2.Right.Rotated(i * Mathf.Tau / 8) * distance) is var near && CanUse(near)) return near;
        return null;
    }

    /// <summary>Takes hold of what is under a finger, or returns null if there is nothing to use.</summary>
    public IHeld? Take(Vector2 finger) => Active && Near(finger) is { } hit && _grips.All(g => g.Hit.Target != hit.Target) ? new Grip(this, hit, finger) : null;

    /// <summary>Where a control is on the screen, for checking without playing. Also knows the name of what is opened.</summary>
    /// <param name="press">Looks for a button that sets the variable when it is pressed, not for a lever or switch that shows it.</param>
    public Vector2? PlaceOf(string variable, bool press = false) => _targets.FirstOrDefault(t => t.Opening?.Name == variable || (press ? t.Control?.Definition.Press.Any(a => a.Set == variable) == true
        : t.Control?.Definition.Variable == variable)) is { } target
        ? GetViewport().GetCamera3D().UnprojectPosition(target.Mesh.GlobalTransform * target.Mesh.Mesh.GetAabb().GetCenter()) : null;

    /// <summary>A control or a button on a screen that is pressed, or a lever that is moved.</summary>
    private sealed class Grip : IHeld
    {
        private readonly CabView _cab;
        // Where the lever would be if it had no stops and notches.
        private double _wanted;

        public Grip(CabView cab, Hit hit, Vector2 place)
        {
            (_cab, Hit, Place) = (cab, hit, place);
            cab._grips.Add(this);
            if (hit.Target.Control is { } control)
            {
                _wanted = control.Value;
                control.Press();
            }
            // What opens may cover the cab or stop the time, so the press ends first.
            else if (hit.Target.Opening is { } opening) Callable.From(opening.Open).CallDeferred();
            else if (hit.Target.Screen is { } screen && PixelAt(hit) is { } pixel) screen.Screen.Press(pixel.X, pixel.Y);
        }

        public Hit Hit { get; }
        public Vector2 Place { get; private set; }

        public void MoveTo(Vector2 place)
        {
            var way = place - Place;
            Place = place;
            if (Hit.Target is not { Control: { Definition.Kind: ControlKind.Lever } lever, Mover: { } mover }) return;
            _wanted = Math.Clamp(_wanted + _cab.Pull(Hit, mover, lever, _wanted, way), lever.Minimum, lever.Maximum);
            lever.MoveTo(_wanted);
        }

        public void LetGo()
        {
            if (!_cab._grips.Remove(this)) return;
            Hit.Target.Control?.Release();
            Hit.Target.Screen?.Screen.Release();
        }
    }

    public bool IsLeverAt(Vector2 mouse) => Active && At(mouse) is { Target.Control.Definition.Kind: ControlKind.Lever };

    public override void _UnhandledInput(InputEvent input)
    {
        // Fingers come through Take.
        if (!Active || TouchMode.IsOn && input is not InputEventMouseButton { ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown }) return;
        switch (input)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } press when At(press.Position) is { } hit:
                LetGo();
                _ = new Grip(this, hit, press.Position);
                GetViewport().SetInputAsHandled();
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false } when _grips.Count > 0:
                LetGo();
                GetViewport().SetInputAsHandled();
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown, Pressed: true } wheel
                when At(wheel.Position) is { Target.Control: { Definition.Kind: ControlKind.Lever } lever }:
                lever.MoveTo(lever.Value + (wheel.ButtonIndex == MouseButton.WheelUp ? 1 : -1) * WheelStep * (lever.Maximum - lever.Minimum));
                GetViewport().SetInputAsHandled();
                break;
            case InputEventMouseMotion motion when _grips is [{ Hit.Target.Control.Definition.Kind: ControlKind.Lever } grip]:
                grip.MoveTo(grip.Place + motion.Relative);
                GetViewport().SetInputAsHandled();
                break;
        }
    }

    private void LetGo()
    {
        foreach (var grip in _grips.ToList()) grip.LetGo();
    }

    /// <summary>How far a lever goes when the mouse or a finger pulls at it: so far that the place that was grabbed stays under it.</summary>
    private double Pull(Hit held, Mover mover, Cab.Control lever, double wanted, Vector2 mouse)
    {
        var camera = GetViewport().GetCamera3D();
        var range = lever.Maximum - lever.Minimum;
        // Where the grabbed place is on the screen, a little before and after its position now.
        var inPart = mover.Node.GlobalTransform.AffineInverse() * held.Target.Mesh.GlobalTransform * held.Local;
        var above = ((Node3D)mover.Node.GetParent()).GlobalTransform;
        Vector2 Seen(double value) => camera.UnprojectPosition(above * PlaceOf(mover, value) * inPart);
        var (low, high) = (Math.Max(lever.Minimum, wanted - range * 0.02), Math.Min(lever.Maximum, wanted + range * 0.02));
        var way = (Seen(high) - Seen(low)) / (float)(high - low);
        // A small lever has only a short way, but the hand needs a longer one. Seen from the end it hardly moves on the screen. Then up and
        // down with the mouse is forwards and back.
        // A finger is less exact than a mouse.
        var height = GetViewport().GetVisibleRect().Size.Y / (float)range;
        var least = height * (TouchMode.IsOn ? 0.15f : 0.05f);
        if (way.Length() < height * 0.01f) way = new Vector2(0, -height * (TouchMode.IsOn ? 0.3f : 0.15f));
        else if (way.Length() < least) way = way.Normalized() * least;
        return mouse.Dot(way) / way.LengthSquared();
    }

    /// <summary>The pixel of a screen at a place on its part, which has to be flat.</summary>
    private static Vector2? PixelAt(Hit hit)
    {
        for (var surface = 0; surface < hit.Target.Mesh.Mesh.GetSurfaceCount(); surface++)
        {
            var arrays = hit.Target.Mesh.Mesh.SurfaceGetArrays(surface);
            var points = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var places = arrays[(int)Mesh.ArrayType.TexUV].AsVector2Array();
            var corners = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
            if (corners.Length == 0) corners = Enumerable.Range(0, points.Length).ToArray();
            if (places.Length != points.Length) continue;
            for (var i = 0; i + 2 < corners.Length; i += 3)
            {
                var (a, b, c) = (corners[i], corners[i + 1], corners[i + 2]);
                var (u, v, w) = (points[b] - points[a], points[c] - points[a], hit.Local - points[a]);
                var (uu, uv, vv, wu, wv) = (u.Dot(u), u.Dot(v), v.Dot(v), w.Dot(u), w.Dot(v));
                var whole = uu * vv - uv * uv;
                if (whole <= 0) continue;
                var (s, t) = ((vv * wu - uv * wv) / whole, (uu * wv - uv * wu) / whole);
                if (s < -0.001f || t < -0.001f || s + t > 1.001f || (points[a] + u * s + v * t).DistanceTo(hit.Local) > 0.01f) continue;
                return (places[a] + (places[b] - places[a]) * s + (places[c] - places[a]) * t) * hit.Target.Screen!.Size;
            }
        }
        return null;
    }

    /// <summary>Says what the mouse points at, or what a finger holds.</summary>
    private void ShowHint()
    {
        var grip = _grips.LastOrDefault();
        var mouse = TouchMode.IsOn && grip is not null ? grip.Place : GetViewport().GetMousePosition();
        var hit = grip?.Hit ?? (IsCovered || TouchMode.IsOn || Input.IsMouseButtonPressed(MouseButton.Right) ? null : At(mouse));
        var text = "";
        if (hit?.Target.Control is { } control)
        {
            text = control.Definition.Name;
            if (control.Definition.Kind == ControlKind.Lever)
                text += $": {control.Value.ToString(control.Maximum - control.Minimum > 10 ? "0" : "0.00", CultureInfo.InvariantCulture)}";
        }
        else if (hit?.Target.Opening is { } opening) text = opening.Name;
        var usable = !TouchMode.IsOn && hit is not null && (hit.Target.Control is not null || hit.Target.Opening is not null || PixelAt(hit) is { } pixel && hit.Target.Screen!.Screen.ButtonAt(pixel.X, pixel.Y) is not null);
        Input.SetDefaultCursorShape(usable ? Input.CursorShape.PointingHand : Input.CursorShape.Arrow);
        (_hint.Visible, _hint.Text) = (text.Length > 0, text);
        _hint.ResetSize();
        // Not under the finger.
        _hint.Position = TouchMode.IsOn ? new Vector2(Math.Max(8, mouse.X - _hint.Size.X / 2), Math.Max(8, mouse.Y - 90)) : mouse + new Vector2(18, 18);
    }

    public override void _ExitTree() => Input.SetDefaultCursorShape();
}
