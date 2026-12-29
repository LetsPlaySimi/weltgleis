using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Weltgleis.Core.Signalling;
using Weltgleis.Core.Track;
using Signal = Weltgleis.Core.Signalling.Signal;

namespace Weltgleis.Game;

/// <summary>
/// Signals and speed boards as simple placeholders: a mast, dark heads with lamps, and boards with figures.
/// Lit lamps also get a small dot of constant size, so that they can be seen from far away like real ones.
/// </summary>
public partial class SignalView : Node3D
{
    private const float LampSpacing = 0.24f;
    private const float MainHeight = 4.8f, DistantHeight = 3.3f, DwarfHeight = 0.7f, OverheadHeight = 7;
    private const float SeenFrom = 2500; // m, further away signals are not drawn

    private sealed record Lit(Lamp Lamp, bool Distant, Node3D Bulb, Node3D Dot);

    private sealed class View
    {
        public required Signal Signal { get; init; }
        public required Node3D Root { get; init; }
        public List<Lit> Lamps { get; } = [];
        public Label3D? Speed { get; set; }
        public Label3D? DistantSpeed { get; set; }
        public (AspectRule?, AspectRule?, double?, double?) Shown { get; set; }
    }

    private readonly List<View> _views = [];
    private readonly SignalRules _rules;
    private readonly StandardMaterial3D _steel = Draw.Material(new Color(0.55f, 0.57f, 0.58f), 0.6f);
    private readonly StandardMaterial3D _black = Draw.Material(new Color(0.04f, 0.04f, 0.045f), 0.7f);
    // One material and one mesh per colour, shared by all lamps.
    private readonly Dictionary<string, (Material Surface, Mesh Bulb, Mesh Dot)> _colours = [];
    private double _time;

    public SignalView(Interlocking interlocking, SignalRules rules)
    {
        _rules = rules;
        foreach (var signal in interlocking.Signals)
            if (Build(signal) is { } view) _views.Add(view);
    }

    public override void _Process(double delta)
    {
        _time += delta;
        var blink = _time % 1 < 0.5;
        var eye = GetViewport().GetCamera3D()?.GlobalPosition ?? Vector3.Zero;
        foreach (var view in _views)
        {
            var (signal, root) = (view.Signal, view.Root);
            var towards = eye - root.Position;
            root.Visible = towards.LengthSquared() < SeenFrom * SeenFrom;
            if (!root.Visible) continue;

            // Lamps shine towards the approaching train only.
            var inFront = towards.X * (float)signal.Forward.X + towards.Z * (float)signal.Forward.Z < 0;
            foreach (var lamp in view.Lamps)
            {
                var aspect = lamp.Distant ? signal.DistantAspect : signal.MainAspect;
                var on = aspect is not null && aspect.Lamps.Contains(lamp.Lamp) && (!lamp.Lamp.Blinking || blink);
                lamp.Bulb.Visible = on;
                lamp.Dot.Visible = on && inFront;
            }

            var now = (signal.MainAspect, signal.DistantAspect, signal.ShownSpeed, signal.ShownDistantSpeed);
            if (now == view.Shown) continue;
            view.Shown = now;
            if (view.Speed is not null) view.Speed.Text = Figure(signal.ShownSpeed);
            if (view.DistantSpeed is not null) view.DistantSpeed.Text = Figure(signal.ShownDistantSpeed);
        }
    }

    private string Figure(double? speed) => speed is { } v ? (v / _rules.DigitUnitKmh).ToString("0") : "";

    private View? Build(Signal signal)
    {
        var tags = signal.Data.Tags;
        var dwarf = tags.GetValueOrDefault("minor:height") == "dwarf" && signal.Main is null
            || tags.GetValueOrDefault("main:height") == "dwarf";
        var shunting = signal.Main is null ? signal.Shunting : null;
        var main = signal.Main?.Aspects ?? shunting?.Aspects;
        // A combined head shows everything itself.
        var distant = signal.Combined is null ? signal.Distant?.Aspects : null;
        var boards = new[] { signal.Distant, signal.Speed, signal.SpeedDistant }.Any(t => t?.Board is not null);
        if (main is null && distant is null && !boards) return null;

        var heading = Math.Atan2(-signal.Forward.X, -signal.Forward.Z);
        var right = new Vector3(-(float)signal.Forward.Z, 0, (float)signal.Forward.X);
        var offset = signal.Overhead ? 0 : (float)signal.Offset;
        var root = new Node3D
        {
            Transform = Draw.ToTransform(new TrackPose(signal.At.X, signal.Height, signal.At.Z, heading, 0))
                .Translated(right * offset),
        };
        AddChild(root);
        var view = new View { Signal = signal, Root = root };

        var mainHeight = dwarf ? DwarfHeight : signal.Overhead ? OverheadHeight : MainHeight;
        var distantHeight = main is null ? mainHeight - 1 : mainHeight - 1.5f;
        var top = main is not null ? mainHeight : distant is not null ? distantHeight : 2.2f;
        if (signal.Overhead)
        {
            // A gantry: a post beside the track and an arm over it.
            Draw.Box(root, new Vector3(0.2f, top + 0.8f, 0.2f), new Vector3(3.4f, (top + 0.8f) / 2, 0), _steel);
            Draw.Box(root, new Vector3(3.5f, 0.15f, 0.15f), new Vector3(1.7f, top + 0.8f, 0), _steel);
        }
        else
            Draw.Box(root, new Vector3(0.12f, top, 0.12f), new Vector3(0, top / 2, -0.12f), _steel);

        if (main is not null) Head(view, main, mainHeight, false, dwarf);
        if (distant is not null) Head(view, distant, distantHeight, true, false);

        // Figures: the speed of this signal above the main head, the announced one below it.
        var speedHeight = main is not null ? mainHeight + 0.95f : 2.6f;
        if (signal.Speed?.Board is { } speed) view.Speed = Board(root, speed, speedHeight);
        if (signal.SpeedDistant?.Board is { } ahead)
            view.DistantSpeed = Board(root, ahead, main is not null ? mainHeight - 2.6f : 1.5f);
        if (main is null && distant is null && signal.Distant?.Board is { } marker) Board(root, marker, 2.2f);

        if (signal.Data.Ref is { } name && main is not null && !dwarf)
        {
            Draw.Box(root, new Vector3(0.5f, 0.24f, 0.03f), new Vector3(0, 1.6f, 0), Draw.Material(new Color(0.85f, 0.85f, 0.85f)));
            root.AddChild(Text(name, new Vector3(0, 1.6f, 0.025f), 0.003f, Colors.Black));
        }
        return view;
    }

    private void Head(View view, AspectRule[] aspects, float height, bool distant, bool dwarf)
    {
        var lamps = aspects.SelectMany(a => a.Lamps).Distinct().ToList();
        var half = lamps.Count == 0 ? 0 : lamps.Max(l => Math.Abs(l.Y));
        var size = new Vector3(0.56f, dwarf ? 0.4f : (float)(2 * half + 1.8) * LampSpacing, 0.2f);
        Draw.Box(view.Root, size, new Vector3(0, height, 0), _black);
        foreach (var lamp in lamps)
        {
            var at = new Vector3((float)lamp.X * LampSpacing, height + (float)lamp.Y * LampSpacing, 0.11f);
            var (_, bulb, dot) = Colour(lamp.Colour);
            var sphere = new MeshInstance3D { Mesh = bulb, Position = at, Visible = false };
            var spot = new MeshInstance3D
            {
                Mesh = dot,
                Position = at + new Vector3(0, 0, 0.1f),
                Visible = false,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            view.Root.AddChild(sphere);
            view.Root.AddChild(spot);
            view.Lamps.Add(new Lit(lamp, distant, sphere, spot));
        }
    }

    private Label3D Board(Node3D root, BoardStyle style, float height)
    {
        var background = Colour(style.Background).Surface;
        if (style.Shape == "triangle")
        {
            // Standing on its tip.
            root.AddChild(new MeshInstance3D
            {
                Mesh = new PrismMesh { Size = new Vector3(0.9f, 0.8f, 0.04f), Material = background },
                Position = new Vector3(0, height, 0),
                RotationDegrees = new Vector3(0, 0, 180),
            });
        }
        else
            Draw.Box(root, new Vector3(0.6f, 0.7f, 0.04f), new Vector3(0, height, 0), background);
        var label = Text("", new Vector3(0, height + (style.Shape == "triangle" ? 0.1f : 0), 0.03f), 0.008f,
            Named(style.Text));
        root.AddChild(label);
        return label;
    }

    private static Label3D Text(string text, Vector3 position, float size, Color colour) => new()
    {
        Text = text,
        Position = position,
        PixelSize = size,
        FontSize = 64,
        Modulate = colour,
        OutlineSize = 0,
        DoubleSided = false,
    };

    private static Color Named(string name) => name switch
    {
        "red" => new Color(1, 0.12f, 0.08f),
        "green" => new Color(0.1f, 1, 0.45f),
        "yellow" => new Color(1, 0.72f, 0.05f),
        "white" => new Color(0.95f, 0.95f, 0.95f),
        _ => new Color(0.04f, 0.04f, 0.045f),
    };

    private (Material Surface, Mesh Bulb, Mesh Dot) Colour(string name)
    {
        if (_colours.TryGetValue(name, out var found)) return found;
        var colour = Named(name);
        var bulb = new StandardMaterial3D { AlbedoColor = colour, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
        var dot = new StandardMaterial3D
        {
            AlbedoColor = colour,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            FixedSize = true,
            BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled,
            DisableFog = true,
        };
        return _colours[name] = (bulb,
            new SphereMesh { Radius = 0.09f, Height = 0.18f, RadialSegments = 12, Rings = 6, Material = bulb },
            new QuadMesh { Size = new Vector2(0.005f, 0.005f), Material = dot });
    }
}
