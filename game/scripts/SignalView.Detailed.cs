using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Weltgleis.Core.Looks;
using Weltgleis.Core.Network;
using Weltgleis.Core.Signalling;
using Weltgleis.Core.Track;
using Weltgleis.Game.Models;
using Signal = Weltgleis.Core.Signalling.Signal;

namespace Weltgleis.Game;

/// <summary>The detailed look of the signals. What they show and where they stand is the same as in the plain one.</summary>
public partial class SignalView
{
    private const float DistantHeight = 3.3f, AloneHeight = 3.8f; // m, the middle of a distant signal below a main one and on its own
    private const float Gap = 0.05f;                              // m between parts one above the other
    private const float PostLength = BeamHeight + BeamDepth / 2 + 0.6f;

    private LookStyle _look = null!;
    private GeoFrame _frame = null!;
    private LodField _field = null!;
    private readonly Dictionary<string, (Mesh Lens, Mesh Glow)> _lights = [];

    private static readonly LodKind GantryPost = new(() => LodModel.Of("surface", level =>
    {
        var to = new ModelBuilder();
        to.Use(Mat.Zinc, new Color(0.6f, 0.62f, 0.62f), 0.3f);
        to.Box(new Vector3(0, PostLength / 2 - 0.6f, 0), new Vector3(0.28f, PostLength, 0.28f), level == 0 ? 0.012f : 0);
        if (level < 2) to.Box(new Vector3(0, -0.13f, 0), new Vector3(0.5f, 0.03f, 0.5f), level == 0 ? 0.004f : 0);
        to.Use(Mat.Concrete, new Color(0.62f, 0.61f, 0.58f), 0.5f, 0.9f);
        to.Box(new Vector3(0, -0.55f, 0), new Vector3(0.9f, 0.8f, 0.9f), level < 2 ? 0.03f : 0);
        return to.ToShape();
    }, 2, 45, 150, Graphics.Last(SeenFrom)));

    private Vector4 LookAt(Variation thing, Point at) => LodBatch.ToLook(Condition.Of(thing, _frame.AlongLine(at)));

    private void BuildDetailed(SignalGantry gantry)
    {
        var batch = new LodBatch(gantry.From.X, gantry.From.Z);
        Vector3 At(Point p, double height) => new((float)(p.X - batch.X), (float)(gantry.Rail + height), (float)(p.Z - batch.Z));
        var look = LookAt(_frame.At(gantry.From), gantry.From);
        var across = gantry.To - gantry.From;
        if (across.Length > 0.1) MastModel.AddBeam(batch, At(gantry.From, BeamHeight), At(gantry.To, BeamHeight), look);
        var basis = new Basis(Vector3.Up, (float)Math.Atan2(-across.Z, across.X));
        foreach (var post in gantry.Posts) batch.Add(GantryPost, new Transform3D(basis, At(post, 0)), look);
        _field.Show(batch);
    }

    /// <summary>The shield of a type, from the looks of the country or, for others, just large enough for its lamps.</summary>
    /// <param name="compact">Under a roof there is no room for a real one.</param>
    private ShieldStyle ShieldOf(SignalType type, bool compact)
    {
        var name = _rules.Types.FirstOrDefault(t => ReferenceEquals(t.Value, type)).Key;
        if (!compact && name is not null && _look.Signals.Shields.GetValueOrDefault(name) is { } known) return known;
        var lamps = type.Aspects!.SelectMany(a => a.Lamps).DistinctBy(l => (l.Colour, l.X, l.Y)).ToList();
        return new()
        {
            Width = 0.56,
            Height = HeadHeight(type.Aspects!),
            Lamps = [.. lamps.Select(l => new LampPlace(l.Colour, [l.X * LampSpacing, l.Y * LampSpacing], l.X, l.Y, compact ? 0.06 : 0.068))],
        };
    }

    private View? BuildDetailed(Signal signal, Support? hanging)
    {
        var low = signal.IsLow && hanging is null;
        var main = signal.Main?.Aspects is not null ? signal.Main : signal.Main is null && signal.Shunting?.Aspects is not null ? signal.Shunting : null;
        // A combined head shows everything itself.
        var distant = signal.Combined is null && signal.Distant?.Aspects is not null ? signal.Distant : null;
        var (speed, ahead) = (signal.Speed?.Board, signal.SpeedDistant?.Board);
        var marker = main is null && distant is null ? signal.Distant?.Board : null;
        if (main is null && distant is null && speed is null && ahead is null && marker is null) return null;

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
        var (heads, boards, rods) = (new List<SignalModel.Head>(), new List<SignalModel.Board>(), new List<SignalModel.Rod>());
        (float Height, float X)? name = null;
        float? stripes = null, mastTop = null;

        void AddHead(SignalType type, bool isDistant, float middle, float x, bool compact)
        {
            var shield = ShieldOf(type, compact);
            heads.Add(new(shield, middle, x));
            foreach (var lamp in type.Aspects!.SelectMany(a => a.Lamps).Distinct())
            {
                var spot = shield.Lamps.FirstOrDefault(l => l.Colour == lamp.Colour && l.X == lamp.X && l.Y == lamp.Y)
                    ?? new(lamp.Colour, [lamp.X * LampSpacing, lamp.Y * LampSpacing]);
                view.Lamps.Add(Light(root, lamp, isDistant, new Vector3(x + (float)spot.At[0], middle + (float)spot.At[1], SignalModel.FrontOfShield + 0.0175f), (float)spot.Radius));
            }
        }
        Label3D? AddBoard(BoardStyle? style, float middle, float x)
        {
            if (style is null) return null;
            boards.Add(new(style, middle, x));
            var label = Text("", new Vector3(x, middle + (style.Shape == "triangle" ? 0.1f : 0), 0.03f), 0.008f, Named(style.Text));
            // White figures on black shine, the others are paint.
            label.Shaded = style.Background != "black";
            root.AddChild(label);
            return label;
        }

        if (hanging?.Roof is { } roof)
        {
            // Side by side, in the same places as in the plain look.
            var (x, step) = (0f, signal.Offset < 0 ? -ColumnWidth : ColumnWidth);
            foreach (var (type, isDistant) in new[] { (main, false), (distant, true) })
            {
                if (type is null) continue;
                var size = HeadHeight(type.Aspects!);
                var middle = roof - BelowRoof - size / 2;
                rods.Add(new(middle, roof, x));
                AddHead(type, isDistant, middle, x, compact: true);
                if (!isDistant) name = (middle - size / 2 - 0.16f, x);
                x += step;
            }
            var next = roof - BelowRoof - BoardSize / 2;
            Label3D? Below(BoardStyle? style)
            {
                if (style is null) return null;
                rods.Add(new(next, roof, x));
                var label = AddBoard(style, next, x);
                next -= BoardSize + Gap;
                return label;
            }
            view.Speed = Below(speed);
            view.DistantSpeed = Below(ahead);
            Below(marker);
        }
        else
        {
            var middle = low ? DwarfHeight : hanging is not null ? OverheadHeight : MainHeight;
            // Everything below the main shield follows downwards. "Free" is where the next part may begin.
            var free = float.PositiveInfinity;
            var top = 0f;
            float Down(float half, float usual)
            {
                var at = Math.Min(usual, free - Gap - half);
                (free, top) = (at - half, Math.Max(top, at));
                return at;
            }
            if (main is not null)
            {
                var half = (float)ShieldOf(main, false).Height / 2;
                AddHead(main, false, Down(half, middle), 0, false);
                if (speed is not null) view.Speed = AddBoard(speed, middle + half + Gap + SignalModel.BoardHeight / 2, 0);
                if (ahead is not null) view.DistantSpeed = AddBoard(ahead, Down(SignalModel.BoardHeight / 2, middle), 0);
            }
            if (distant is not null)
                AddHead(distant, true, Down((float)ShieldOf(distant, false).Height / 2, main is null ? hanging is null ? AloneHeight : middle : hanging is null ? DistantHeight : middle - 1.5f), 0, false);
            if (main is null)
            {
                // Boards on their own are near the ground, or in the place of the head on a gantry.
                var usual = hanging is null ? 2.6f : middle;
                if (speed is not null) view.Speed = AddBoard(speed, Down(SignalModel.BoardHeight / 2, usual), 0);
                if (ahead is not null) view.DistantSpeed = AddBoard(ahead, Down(SignalModel.BoardHeight / 2, usual), 0);
                if (marker is not null) AddBoard(marker, Down(SignalModel.BoardHeight / 2, 2.2f), 0);
            }

            if (hanging is not null)
            {
                rods.Add(new(free + 0.1f, BeamHeight, 0, BeamBehind - 0.1f));
                if (main is not null) name = (free - 0.16f, 0);
            }
            else if (low) mastTop = middle;
            else
            {
                mastTop = main is not null ? middle + 0.1f : top;
                if (main is not null)
                {
                    name = (Math.Max(0.9f, Math.Min(free - 0.4f, 3.35f)), 0);
                    var plate = (float)_look.Signals.MastPlate.Sum(s => s.Height);
                    if (plate > 0 && signal.Main is not null && heads[0].Style.MastPlate && name.Value.Height - 0.25f - plate > 0.8f) stripes = Math.Min(1.55f, name.Value.Height - 0.25f - plate);
                }
            }
        }

        if (signal.Data.Ref is not { } words || main is null || low) name = null;
        else if (name is { } at)
        {
            var onMast = mastTop is not null;
            if (!onMast) root.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.5f, 0.24f, 0.02f), Material = Draw.Material(new Color(0.85f, 0.85f, 0.83f)) }, Position = new Vector3(at.X, at.Height, -0.01f) });
            // A long name, such as "62P1", goes into two lines.
            var text = onMast && words.Length > 3 ? words.Insert(words.Length - 2, "\n") : words;
            var label = Text(text, new Vector3(at.X, at.Height, onMast ? SignalModel.NameInFront : 0.005f), onMast ? text == words ? 0.0021f : 0.0018f : 0.003f, new Color(0.05f, 0.05f, 0.05f));
            (label.Shaded, label.LineSpacing, label.VisibilityRangeEnd) = (true, -14, 200);
            root.AddChild(label);
        }

        var parts = new SignalModel.Parts(heads, boards, rods, mastTop is null ? null : name?.Height, stripes, mastTop, low, _look.Signals.MastPlate);
        var batch = new LodBatch(root.Position.X, root.Position.Z);
        batch.Add(SignalModel.KindOf(parts), new Transform3D(root.Basis, new Vector3(0, root.Position.Y, 0)), LookAt(Variation.Of(signal.Data.Id), signal.At));
        _field.Show(batch);
        return view;
    }

    /// <summary>The lens when it is lit, and a glow of constant size that can be seen from far away.</summary>
    private Lit Light(Node3D root, Lamp lamp, bool distant, Vector3 at, float radius)
    {
        if (!_lights.TryGetValue(lamp.Colour, out var made))
        {
            var lens = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/lamp.gdshader") };
            lens.SetShaderParameter("tint", Shining(lamp.Colour));
            var glow = new StandardMaterial3D
            {
                AlbedoColor = Shining(lamp.Colour),
                AlbedoTexture = Glow(),
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                FixedSize = true,
                BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled,
                DisableFog = true,
            };
            _lights[lamp.Colour] = made = (new QuadMesh { Size = Vector2.One, Material = lens }, new QuadMesh { Size = new Vector2(0.0085f, 0.0085f), Material = glow });
        }
        var shining = new MeshInstance3D { Mesh = made.Lens, Position = at, Scale = new Vector3(2 * radius, 2 * radius, 1), Visible = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        var spot = new MeshInstance3D { Mesh = made.Glow, Position = at + new Vector3(0, 0, 0.1f), Visible = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, VisibilityRangeBegin = 12 };
        root.AddChild(shining);
        root.AddChild(spot);
        return new Lit(lamp, distant, shining, spot);
    }

    /// <summary>The colours of light behind coloured glass, stronger than those of paint.</summary>
    private static Color Shining(string name) => name switch
    {
        "red" => new Color(1, 0.03f, 0.04f),
        "green" => new Color(0.1f, 1, 0.5f),
        "yellow" => new Color(1, 0.62f, 0.05f),
        _ => new Color(1, 0.97f, 0.9f),
    };

    private static GradientTexture2D? _glow;

    private static GradientTexture2D Glow() => _glow ??= new GradientTexture2D
    {
        Gradient = new Gradient { Offsets = [0, 0.35f, 0.6f, 1], Colors = [Colors.White, Colors.White, new Color(1, 1, 1, 0.35f), new Color(1, 1, 1, 0)] },
        Fill = GradientTexture2D.FillEnum.Radial,
        FillFrom = new Vector2(0.5f, 0.5f),
        FillTo = new Vector2(1, 0.5f),
        Width = 32,
        Height = 32,
    };
}
