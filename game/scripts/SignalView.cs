using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Weltgleis.Core.Looks;
using Weltgleis.Core.Network;
using Weltgleis.Core.Signalling;
using Weltgleis.Core.Terrain;
using Weltgleis.Core.Track;
using Weltgleis.Game.Models;
using Signal = Weltgleis.Core.Signalling.Signal;

namespace Weltgleis.Game;

/// <summary>
/// Signals and speed boards. In the plain look they are a mast, dark heads with lamps, and boards with figures; SignalView.Detailed.cs
/// has the other one.
/// Lit lamps also get a small dot of constant size, so that they can be seen from far away like real ones.
/// </summary>
public partial class SignalView : Node3D
{
    private const float LampSpacing = 0.24f;
    private const float MainHeight = 4.8f, DwarfHeight = 0.7f, OverheadHeight = 7;
    private const float BeamHeight = 8.4f, BeamDepth = 0.5f, BeamBehind = 0.45f; // m, the middle of a gantry's beam, behind the heads
    private const float SeenFrom = 2500; // m, further away signals are not drawn

    private const float ColumnWidth = 0.7f, BelowRoof = 0.15f, BoardSize = 0.7f; // m, for signals under the roof of a platform
    private const double FromPlatformEdge = 0.75; // m, so that a head is under the roof as a whole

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

    /// <summary>What a signal without a mast hangs from.</summary>
    /// <param name="Rail">Height of the rail, from which all others are counted.</param>
    /// <param name="Roof">Underside of the roof of a platform, or null for a gantry.</param>
    private readonly record struct Support(Point At, double Rail, float? Roof);

    public SignalView(Interlocking interlocking, SignalRules rules, TrackGraph graph, IReadOnlyList<PlatformPiece> platforms,
        IReadOnlyList<StationStyle> styles)
    {
        _rules = rules;
        var detailed = Graphics.Current.Signals;
        if (detailed)
        {
            (_look, _frame) = (LookStyle.For(platforms.Select(p => p.Platform.Country).FirstOrDefault(c => c.Length > 0) ?? "", Library.LoadLooks()), GeoFrame.Of(graph.Data));
            AddChild(_field = new LodField());
        }
        var hanging = new Dictionary<Signal, Support>();
        foreach (var signal in interlocking.Signals)
        {
            if (signal.Overhead || signal.IsLow || signal.IsInTrack) continue;
            if (PlatformLayout.UnderRoof(platforms, signal.Mast, FromPlatformEdge) is not { } place) continue;
            var surface = StationView.SurfaceHeight(place.Platform, StationStyle.For(place.Platform.Country, styles));
            hanging[signal] = new(place.At, place.Rail, (float)surface + StationView.RoofHeight);
        }
        foreach (var gantry in SignalGantries.Build(interlocking.Signals.Where(s => !hanging.ContainsKey(s)).ToList(), graph))
        {
            foreach (var (signal, at) in gantry.Signals) hanging[signal] = new(at, gantry.Rail, null);
            if (detailed) BuildDetailed(gantry);
            else Build(gantry);
        }
        foreach (var signal in interlocking.Signals)
        {
            Support? from = hanging.TryGetValue(signal, out var place) ? place : null;
            if ((detailed ? BuildDetailed(signal, from) : Build(signal, from)) is { } view) _views.Add(view);
        }
    }

    /// <summary>The posts and the beam; the signals hang on it by themselves.</summary>
    private void Build(SignalGantry gantry)
    {
        var (from, to) = (gantry.From, gantry.To);
        var across = to - from;
        var middle = from + across * 0.5;
        // Local +X runs along the beam.
        var root = new Node3D
        {
            Transform = new Transform3D(new Basis(Vector3.Up, (float)Math.Atan2(-across.Z, across.X)),
                new Vector3((float)middle.X, (float)gantry.Rail, (float)middle.Z)),
        };
        AddChild(root);
        var length = (float)across.Length;
        // Two bars with struts between them, so that it does not look like a wall.
        foreach (var side in new[] { -0.5f, 0.5f })
            Beam(root, new Vector3(length + 0.3f, 0.12f, 0.3f), new Vector3(0, BeamHeight + side * BeamDepth, 0));
        var struts = Math.Max(1, (int)Math.Round(length / 1.5f));
        for (var i = 0; i <= struts; i++)
            Beam(root, new Vector3(0.08f, BeamDepth, 0.08f), new Vector3(length * ((float)i / struts - 0.5f), BeamHeight, 0));
        foreach (var post in gantry.Posts)
        {
            const float below = 0.6f; // m, down into the ballast
            var x = (float)((post - middle).X * across.X + (post - middle).Z * across.Z) / Math.Max(length, 0.01f);
            Beam(root, new Vector3(0.3f, BeamHeight + BeamDepth / 2 + below, 0.3f), new Vector3(x, (BeamHeight + BeamDepth / 2 - below) / 2, 0));
        }
    }

    private void Beam(Node3D root, Vector3 size, Vector3 at) => Draw.Box(root, size, at, _steel).VisibilityRangeEnd = SeenFrom;

    public override void _Process(double delta)
    {
        _time += delta;
        var blink = _time % 1 < 0.5;
        var eye = ToLocal(GetViewport().GetCamera3D()?.GlobalPosition ?? Vector3.Zero);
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

    /// <param name="hanging">What it hangs from, if it does not have its own mast.</param>
    private View? Build(Signal signal, Support? hanging)
    {
        var dwarf = signal.IsLow && hanging is null;
        var shunting = signal.Main is null ? signal.Shunting : null;
        var main = signal.Main?.Aspects ?? shunting?.Aspects;
        // A combined head shows everything itself.
        var distant = signal.Combined is null ? signal.Distant?.Aspects : null;
        var boards = new[] { signal.Distant, signal.Speed, signal.SpeedDistant }.Any(t => t?.Board is not null);
        if (main is null && distant is null && !boards) return null;

        var heading = Math.Atan2(-signal.Forward.X, -signal.Forward.Z);
        var right = new Vector3(-(float)signal.Forward.Z, 0, (float)signal.Forward.X);
        var root = new Node3D
        {
            Transform = hanging is { } place
                ? Draw.ToTransform(new TrackPose(place.At.X, place.Rail, place.At.Z, heading, 0)).TranslatedLocal(new Vector3(0, 0, place.Roof is null ? BeamBehind : 0))
                : Draw.ToTransform(new TrackPose(signal.At.X, signal.Height, signal.At.Z, heading, 0)).Translated(right * (float)signal.Offset),
        };
        AddChild(root);
        var view = new View { Signal = signal, Root = root };
        if (hanging?.Roof is { } roof)
        {
            HangFromRoof(view, main, distant, roof);
            return view;
        }

        var mainHeight = dwarf ? DwarfHeight : hanging is not null ? OverheadHeight : MainHeight;
        var distantHeight = main is not null ? mainHeight - 1.5f : hanging is null ? mainHeight - 1 : mainHeight;
        // Boards without lamps: near the ground, or in the place of the head on a gantry.
        var boardHeight = hanging is null ? 2.2f : mainHeight;
        var top = main is not null ? mainHeight : distant is not null ? distantHeight : boardHeight;
        if (hanging is not null)
        {
            // A bar down from the beam, and a short one that holds it.
            var bottom = main is not null && distant is not null ? distantHeight : top;
            Draw.Box(root, new Vector3(0.1f, BeamHeight - bottom, 0.1f), new Vector3(0, (BeamHeight + bottom) / 2, -0.15f), _steel);
            Draw.Box(root, new Vector3(0.1f, 0.1f, BeamBehind - 0.1f), new Vector3(0, BeamHeight - BeamDepth / 2, -BeamBehind / 2 - 0.05f), _steel);
        }
        else
            Draw.Box(root, new Vector3(0.12f, top, 0.12f), new Vector3(0, top / 2, -0.12f), _steel);

        if (main is not null) Head(view, main, mainHeight, false, dwarf);
        if (distant is not null) Head(view, distant, distantHeight, true, false);

        // Figures: the speed of this signal above the main head, the announced one below it.
        var speedHeight = main is not null ? mainHeight + 0.95f : boardHeight + 0.4f;
        if (signal.Speed?.Board is { } speed) view.Speed = Board(root, speed, speedHeight);
        if (signal.SpeedDistant?.Board is { } ahead)
            view.DistantSpeed = Board(root, ahead, main is null ? boardHeight - 0.7f
                : hanging is null ? mainHeight - 2.6f : (distant is null ? mainHeight : distantHeight) - 1.2f);
        if (main is null && distant is null && signal.Distant?.Board is { } marker) Board(root, marker, boardHeight);

        if (signal.Data.Ref is { } name && main is not null && !dwarf)
        {
            // On a gantry the name is on the beam, beside the signal.
            var plate = hanging is null ? new Vector3(0, 1.6f, 0) : new Vector3(0.7f, BeamHeight, -BeamBehind + 0.2f);
            Plate(root, name, plate);
        }
        return view;
    }

    /// <summary>
    /// Under a roof there is no room for one above the other, so the parts hang side by side: the main head next to the
    /// track, then the distant one, then the boards.
    /// </summary>
    private void HangFromRoof(View view, AspectRule[]? main, AspectRule[]? distant, float roof)
    {
        var (signal, root) = (view.Signal, view.Root);
        var (x, step) = (0f, signal.Offset < 0 ? -ColumnWidth : ColumnWidth);
        void Rod(float bottom) => Draw.Box(root, new Vector3(0.08f, roof - bottom, 0.08f), new Vector3(x, (roof + bottom) / 2, -0.14f), _steel);
        foreach (var (aspects, isDistant) in new[] { (main, false), (distant, true) })
        {
            if (aspects is null) continue;
            var size = HeadHeight(aspects);
            var middle = roof - BelowRoof - size / 2;
            Rod(middle);
            Head(view, aspects, middle, isDistant, false, x);
            if (!isDistant && signal.Data.Ref is { } name) Plate(root, name, new Vector3(x, middle - size / 2 - 0.16f, 0));
            x += step;
        }

        var height = roof - BelowRoof - BoardSize / 2;
        var next = height;
        Label3D? Below(BoardStyle? style)
        {
            if (style is null) return null;
            Rod(next);
            var label = Board(root, style, next, x);
            next -= BoardSize + 0.05f;
            return label;
        }
        view.Speed = Below(signal.Speed?.Board);
        view.DistantSpeed = Below(signal.SpeedDistant?.Board);
        if (main is null && distant is null) Below(signal.Distant?.Board);
    }

    private static void Plate(Node3D root, string name, Vector3 at)
    {
        Draw.Box(root, new Vector3(0.5f, 0.24f, 0.03f), at, Draw.Material(new Color(0.85f, 0.85f, 0.85f)));
        root.AddChild(Text(name, at + new Vector3(0, 0, 0.025f), 0.003f, Colors.Black));
    }

    private static float HeadHeight(AspectRule[] aspects) =>
        (float)(2 * aspects.SelectMany(a => a.Lamps).Select(l => Math.Abs(l.Y)).DefaultIfEmpty().Max() + 1.8) * LampSpacing;

    private void Head(View view, AspectRule[] aspects, float height, bool distant, bool dwarf, float x = 0)
    {
        var lamps = aspects.SelectMany(a => a.Lamps).Distinct().ToList();
        var size = new Vector3(0.56f, dwarf ? 0.4f : HeadHeight(aspects), 0.2f);
        Draw.Box(view.Root, size, new Vector3(x, height, 0), _black);
        foreach (var lamp in lamps)
        {
            var at = new Vector3(x + (float)lamp.X * LampSpacing, height + (float)lamp.Y * LampSpacing, 0.11f);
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

    private Label3D Board(Node3D root, BoardStyle style, float height, float x = 0)
    {
        var background = Colour(style.Background).Surface;
        if (style.Shape == "triangle")
        {
            // Standing on its tip.
            root.AddChild(new MeshInstance3D
            {
                Mesh = new PrismMesh { Size = new Vector3(0.9f, 0.8f, 0.04f), Material = background },
                Position = new Vector3(x, height, 0),
                RotationDegrees = new Vector3(0, 0, 180),
            });
        }
        else
            Draw.Box(root, new Vector3(0.6f, BoardSize, 0.04f), new Vector3(x, height, 0), background);
        var label = Text("", new Vector3(x, height + (style.Shape == "triangle" ? 0.1f : 0), 0.03f), 0.008f,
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
