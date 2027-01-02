using System;
using System.Linq;
using Godot;
using Weltgleis.Core.Cabin;
using Weltgleis.Core.Timetables;
using Weltgleis.Game.Driving;
using Weltgleis.Game.Style;

namespace Weltgleis.Game.Cabin;

/// <summary>A tablet on the desk of the driver that shows the timetable. Its place comes from the cab, the tablet itself is the same in all.</summary>
public partial class TabletView : Node3D
{
    // Metres. About the size of a usual tablet of 11 inches.
    private const float Width = 0.25f, Depth = 0.18f, Thickness = 0.007f, Edge = 0.011f, Corner = 0.012f;
    private const int PixelWidth = 1000;
    private const double LookAgain = 0.25; // s

    private readonly Page _page;
    private readonly SubViewport _picture;
    private double _since = LookAgain;

    /// <param name="place">In the axes of Blender, seen from the origin of the cab.</param>
    public TabletView(CabTablet place, Journey journey)
    {
        Name = "Tablet";
        var at = place.At.Select(a => (float)a).ToArray();
        // Blender has -Y where a model has +Z. Here the lower edge is at the origin, and +Z is away from the driver.
        Transform = new Transform3D(new Basis(Vector3.Up, Mathf.DegToRad((float)place.Turn)) * new Basis(Vector3.Left, Mathf.DegToRad((float)place.Lean)), new Vector3(at[0], at[2], -at[1]));

        var case_ = Draw.Material(new Color(0.2f, 0.21f, 0.22f), 0.45f);
        case_.Metallic = 0.6f;
        AddChild(new MeshInstance3D { Mesh = Body(case_, Draw.Material(new Color(0.01f, 0.01f, 0.012f), 0.15f)) });
        // What it leans on.
        if (place.Lean > 5)
        {
            var (along, lean) = (Depth * 0.8f, Mathf.DegToRad((float)place.Lean));
            var height = along * Mathf.Sin(lean);
            var leg = Draw.Box(this, new Vector3(Width * 0.5f, height, 0.003f), default, case_);
            leg.Transform = new Transform3D(new Basis(Vector3.Right, lean), new Vector3(0, 0, along) + new Basis(Vector3.Right, lean) * new Vector3(0, -height / 2, 0));
        }

        var size = new Vector2(Width - 2 * Edge, Depth - 2 * Edge);
        _page = new Page(journey, new Vector2I(PixelWidth, Mathf.RoundToInt(PixelWidth * size.Y / size.X)));
        _picture = new SubViewport { Size = _page.Size, RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled, Disable3D = true };
        _picture.AddChild(_page);
        AddChild(_picture);
        var glass = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/screen.gdshader") };
        glass.SetShaderParameter("picture", _picture.GetTexture());
        // A quad faces +Z. The driver looks along +Z and has -X on the right.
        AddChild(Screen = new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = size, Material = glass },
            Transform = new Transform3D(new Basis(Vector3.Left, Vector3.Back, Vector3.Up), new Vector3(0, Thickness + 0.0008f, Depth / 2)),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });
    }

    public MeshInstance3D Screen { get; }

    public override void _Process(double delta)
    {
        if ((_since += delta) < LookAgain) return;
        _since = 0;
        if (!_page.HasChanged()) return;
        _page.QueueRedraw();
        _picture.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
    }

    /// <summary>A flat plate with round corners: the case, and the glass on top.</summary>
    private static ArrayMesh Body(Material sides, Material top)
    {
        const int steps = 6;
        var outline = Enumerable.Range(0, 4).SelectMany(corner => Enumerable.Range(0, steps + 1).Select(i =>
        {
            var (x, z) = (corner is 0 or 3 ? 1 : -1, corner < 2 ? 1 : -1);
            var angle = (corner + (float)i / steps) * Mathf.Pi / 2;
            return new Vector2(x * (Width / 2 - Corner) + Corner * Mathf.Cos(angle), Depth / 2 + z * (Depth / 2 - Corner) + Corner * Mathf.Sin(angle));
        })).ToArray();
        var middle = new Vector2(0, Depth / 2);
        ArrayMesh? mesh = null;
        void Surface(Material material, Action<SurfaceTool> fill)
        {
            using var tool = new SurfaceTool();
            tool.Begin(Mesh.PrimitiveType.Triangles);
            fill(tool);
            tool.SetMaterial(material);
            mesh = tool.Commit(mesh);
        }
        static Vector3 In(Vector2 place, float height) => new(place.X, height, place.Y);
        void Around(Action<Vector2, Vector2> piece)
        {
            for (var i = 0; i < outline.Length; i++) piece(outline[i], outline[(i + 1) % outline.Length]);
        }
        static void Triangle(SurfaceTool tool, Vector3 normal, Vector3 a, Vector3 b, Vector3 c)
        {
            // The front of a triangle is where its corners run clockwise.
            if ((b - a).Cross(c - a).Dot(normal) > 0) (b, c) = (c, b);
            foreach (var corner in new[] { a, b, c })
            {
                tool.SetNormal(normal);
                tool.AddVertex(corner);
            }
        }
        Surface(top, tool => Around((a, b) => Triangle(tool, Vector3.Up, In(middle, Thickness), In(a, Thickness), In(b, Thickness))));
        Surface(sides, tool => Around((a, b) =>
        {
            // The corners run from +X to +Z, so this points away from the middle.
            var outwards = Vector3.Up.Cross(In(b, 0) - In(a, 0)).Normalized();
            Triangle(tool, outwards, In(a, 0), In(b, 0), In(b, Thickness));
            Triangle(tool, outwards, In(a, 0), In(b, Thickness), In(a, Thickness));
            Triangle(tool, Vector3.Down, In(middle, 0), In(a, 0), In(b, 0));
        }));
        return mesh!;
    }

    /// <summary>The next stops in large letters, because the whole tablet is small from the driver's seat.</summary>
    private sealed partial class Page(Journey journey, Vector2I size) : Node2D
    {
        private const int Rows = 5, Head = 130, Titles = 62, Space = 36, ArrivalAt = 770, DepartureAt = 964;

        private sealed record Line(string Name, string Arrival, string Departure, bool IsNow, bool IsPast);

        private Line[] _lines = [];
        private string _clock = "", _delay = "", _shown = "";

        public Vector2I Size => size;

        /// <summary>Looks at the timetable again.</summary>
        public bool HasChanged()
        {
            var calls = journey.Calls;
            var now = journey.Here ?? journey.Next;
            var at = Math.Max(0, calls.ToList().IndexOf(now!));
            // The last stop stays above the next one, as long as not all of the rest fits.
            var first = Math.Clamp(at - 1, 0, Math.Max(0, calls.Count - Rows));
            _lines = [.. calls.Skip(first).Take(Rows).Select((call, i) => new Line(call.Plan.Name, call.IsSkipped ? "missed" : TimetableScreen.Clock(call.Plan.Arrival), TimetableScreen.Clock(call.Plan.Departure),
                first + i == at, first + i < at))];
            _clock = TimetableScreen.Clock(journey.Now);
            _delay = Journey.Minutes(journey.Delay) is > 0 and var late ? $"+{late} min" : "";
            var shown = string.Join("|", _lines.Select(l => l.ToString()).Append(_clock).Append(_delay).Append(Design.Settings.Appearance.ToString()));
            if (shown == _shown) return false;
            _shown = shown;
            return true;
        }

        public override void _Draw()
        {
            var colour = Design.Colour;
            void Write(Font font, float x, float y, string text, int height, Color ink, HorizontalAlignment align) => HudPaint.Write(this, font, new Vector2(x, y), text, height, ink, align);
            DrawRect(new Rect2(Vector2.Zero, size), colour.Paper);
            DrawRect(new Rect2(0, 0, size.X, Head), colour.Strong);
            Write(Design.Bold, Space, 92, journey.IsFinished ? "Arrived" : "Timetable", 76, colour.OnStrong, HorizontalAlignment.Left);
            Write(Design.Figures, DepartureAt, 95, _clock, 88, colour.OnStrong, HorizontalAlignment.Right);
            if (_delay.Length > 0)
            {
                DrawRect(new Rect2(500, 26, 230, Head - 52), Design.Red);
                Write(Design.Figures, 615, 88, _delay, 60, Colors.White, HorizontalAlignment.Center);
            }
            Write(Design.Medium, Space, Head + 48, "Stop", 38, colour.Ink, HorizontalAlignment.Left);
            Write(Design.Medium, ArrivalAt, Head + 48, "Arrive", 38, colour.Ink, HorizontalAlignment.Right);
            Write(Design.Medium, DepartureAt, Head + 48, "Leave", 38, colour.Ink, HorizontalAlignment.Right);

            var row = (float)(size.Y - Head - Titles) / Rows;
            for (var i = 0; i < _lines.Length; i++)
            {
                var (line, top) = (_lines[i], Head + Titles + row * i);
                var ink = line.IsNow ? colour.OnAccent : line.IsPast ? colour.Ink with { A = 0.5f } : colour.Ink;
                if (line.IsNow) DrawRect(new Rect2(0, top, size.X, row), colour.Accent);
                else DrawRect(new Rect2(0, top, size.X, 2), colour.Ink with { A = 0.35f });
                var (font, height) = (line.IsNow ? Design.CondensedBold : Design.CondensedSemiBold, 62);
                while (height > 34 && HudPaint.WidthOf(font, line.Name, height) > ArrivalAt - 170 - Space) height -= 2;
                Write(font, Space, top + row * 0.7f, line.Name, height, ink, HorizontalAlignment.Left);
                Write(Design.Figures, ArrivalAt, top + row * 0.7f, line.Arrival, 62, ink, HorizontalAlignment.Right);
                Write(Design.Figures, DepartureAt, top + row * 0.7f, line.Departure, 62, ink, HorizontalAlignment.Right);
            }
        }
    }
}
