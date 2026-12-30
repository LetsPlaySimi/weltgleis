using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Weltgleis.Game.Models;

/// <summary>What a part is made of. The order is that of the constants in surface.gdshader.</summary>
internal enum Mat { Zinc, Paint, Rust, Polished, Concrete, Wood, Glass, Sheet, Ceramic, Rubber, Aluminium, BirchBark, RoughBark, Stone }

/// <summary>The outline of a bar, counterclockwise. Round corners have several points, sharp ones two in the same place.</summary>
internal sealed class Outline2D
{
    public readonly record struct Point(Vector2 At, Vector2 Normal, float Edge, bool Joined);

    /// <summary>Joined says that there is a face from this point to the next one.</summary>
    public List<Point> Points { get; } = [];
    public Vector2[] Corners { get; private init; } = [];

    /// <param name="radius">Of the rounding, 0 for sharp corners.</param>
    /// <param name="steps">Faces in each rounding. With two or more the middle of it counts as an edge where paint wears off.</param>
    public static Outline2D Of(Vector2[] corners, float radius = 0, int steps = 2)
    {
        var result = new Outline2D { Corners = corners };
        var n = corners.Length;
        for (var i = 0; i < n; i++)
        {
            var (before, at, after) = (corners[(i + n - 1) % n], corners[i], corners[(i + 1) % n]);
            var (d0, d1) = ((at - before).Normalized(), (after - at).Normalized());
            var (n0, n1) = (new Vector2(d0.Y, -d0.X), new Vector2(d1.Y, -d1.X));
            var turn = d0.Cross(d1);
            var r = Math.Min(radius, 0.45f * Math.Min(at.DistanceTo(before), at.DistanceTo(after)));
            if (r <= 0 || Math.Abs(turn) < 0.02f)
            {
                result.Points.Add(new(at, n0, 0, false));
                result.Points.Add(new(at, n1, 0, true));
                continue;
            }
            for (var k = 0; k <= steps; k++)
            {
                var t = (float)k / steps;
                // A quadratic curve is close enough to an arc of this size.
                var p = (at - d0 * r).Lerp(at, t).Lerp(at.Lerp(at + d1 * r, t), t);
                result.Points.Add(new(p, n0.Lerp(n1, t).Normalized(), turn > 0 && k > 0 && k < steps ? 1 : 0, true));
            }
        }
        return result;
    }

    public static Outline2D Rectangle(float width, float height, float radius = 0, int steps = 2) =>
        Of([new(-width / 2, -height / 2), new(width / 2, -height / 2), new(width / 2, height / 2), new(-width / 2, height / 2)], radius, steps);

    /// <summary>A U with the back on the left and the open side on the right.</summary>
    public static Outline2D Channel(float width, float height, float web, float flange, float radius = 0) => Of(
    [
        new(-width / 2, -height / 2), new(width / 2, -height / 2), new(width / 2, -height / 2 + flange), new(-width / 2 + web, -height / 2 + flange),
        new(-width / 2 + web, height / 2 - flange), new(width / 2, height / 2 - flange), new(width / 2, height / 2), new(-width / 2, height / 2),
    ], radius, 2);

    /// <summary>An L with its corner at the origin and the legs along +X and +Y.</summary>
    public static Outline2D Angle(float leg, float thickness, float radius = 0) =>
        Of([new(0, 0), new(leg, 0), new(leg, thickness), new(thickness, thickness), new(thickness, leg), new(0, leg)], radius, 2);

    public static Outline2D Circle(float radius, int sides)
    {
        var result = new Outline2D { Corners = Enumerable.Range(0, sides).Select(i => Vector2.FromAngle(Mathf.Tau * i / sides) * radius).ToArray() };
        foreach (var c in result.Corners) result.Points.Add(new(c, c.Normalized(), 0, true));
        return result;
    }
}

/// <summary>
/// Builds the shape of a model from bars, boxes, tubes and turned parts. Every corner also carries what it is made of and where
/// it weathers, for surface.gdshader. Safe to use in the background.
/// </summary>
internal sealed class ModelBuilder
{
    /// <summary>The finished shape. Making a mesh of it is for the main thread.</summary>
    public sealed record Shape(Vector3[] Vertices, Vector3[] Normals, Vector2[] Uvs, Vector2[] Uvs2, Color[] Colours, byte[] Wear, int[] Indices)
    {
        public int Triangles => Indices.Length / 3;

        public ArrayMesh ToMesh(Material material, ArrayMesh? into = null)
        {
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = Vertices;
            arrays[(int)Mesh.ArrayType.Normal] = Normals;
            arrays[(int)Mesh.ArrayType.TexUV] = Uvs;
            arrays[(int)Mesh.ArrayType.TexUV2] = Uvs2;
            arrays[(int)Mesh.ArrayType.Color] = Colours;
            arrays[(int)Mesh.ArrayType.Custom0] = Wear;
            arrays[(int)Mesh.ArrayType.Index] = Indices;
            var mesh = into ?? new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays,
                flags: (Mesh.ArrayFormat)((long)Mesh.ArrayCustomFormat.Rgba8Unorm << (int)Mesh.ArrayFormat.FormatCustom0Shift));
            mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, material);
            return mesh;
        }
    }

    private readonly List<Vector3> _vertices = [], _normals = [];
    private readonly List<Vector2> _uvs = [], _uvs2 = [];
    private readonly List<Color> _colours = [];
    private readonly List<byte> _wear = [];
    private readonly List<int> _indices = [];

    // ---- The state for the parts that follow

    public Mat Material { get; set; }
    /// <summary>The average colour that the part shall have, as sRGB.</summary>
    public Color Tint { get; set; } = Colors.White;
    /// <summary>From 0 to 1, how much rust runs down from bolts and edges above.</summary>
    public float Runs { get; set; }
    /// <summary>From 0 to 1, how much sky the part sees.</summary>
    public float Open { get; set; } = 1;
    /// <summary>Where the part is in the model.</summary>
    public Transform3D Place { get; set; } = Transform3D.Identity;
    /// <summary>Height of the rails in the model, from which the dirt is counted.</summary>
    public float Rail { get; set; }

    public ModelBuilder Use(Mat material, Color tint, float runs = 0, float open = 1)
    {
        (Material, Tint, Runs, Open) = (material, tint, runs, open);
        return this;
    }

    public Shape ToShape() => new([.. _vertices], [.. _normals], [.. _uvs], [.. _uvs2], [.. _colours], [.. _wear], [.. _indices]);

    // ---- Corners and faces

    public int Vertex(Vector3 at, Vector3 normal, Vector2 uv, float edge = 0)
    {
        at = Place * at;
        normal = (Place.Basis * normal).Normalized();
        _vertices.Add(at);
        _normals.Add(normal);
        _uvs.Add(uv);
        _uvs2.Add(new(at.Y - Rail, 0));
        _colours.Add(Tint);
        var open = Open * (normal.Y < -0.5f ? 0.6f : 1);
        _wear.AddRange([(byte)Material, Byte(edge), Byte(Runs), Byte(open)]);
        return _vertices.Count - 1;
    }

    /// <summary>Says how high a corner is above the rails where the model itself is not level.</summary>
    public void Height(int vertex, float height) => _uvs2[vertex] = new(height, 0);

    private static byte Byte(float share) => (byte)Math.Clamp(share * 255 + 0.5f, 0, 255);

    /// <summary>A triangle that is seen from the side to which its normals point, whatever the order of its corners.</summary>
    public void Triangle(int a, int b, int c)
    {
        var geometric = (_vertices[b] - _vertices[a]).Cross(_vertices[c] - _vertices[a]);
        // Godot draws the side from which the corners go clockwise.
        if (geometric.Dot(_normals[a] + _normals[b] + _normals[c]) > 0) (b, c) = (c, b);
        _indices.AddRange([a, b, c]);
    }

    public void Quad(int a, int b, int c, int d)
    {
        Triangle(a, b, c);
        Triangle(a, c, d);
    }

    // ---- Parts

    /// <summary>A bar with the same outline all the way.</summary>
    /// <param name="up">Where the Y of the outline points. X is to the right as seen from the end, looking back at the start.</param>
    /// <param name="bevel">Metres that are taken off the edges at both ends.</param>
    public void Bar(Outline2D outline, Vector3 from, Vector3 to, Vector3 up, float bevel = 0, bool caps = true, float endScale = 1)
    {
        var axis = (to - from).Normalized();
        var right = up.Cross(axis).Normalized();
        up = axis.Cross(right);
        var length = from.DistanceTo(to);
        // Along the bar: position, how much the outline shrinks, whether the ring is an edge.
        List<(float Along, float Inset)> rings = bevel > 0 && caps ? [(0, bevel), (bevel, 0), (length - bevel, 0), (length, bevel)] : [(0, 0), (length, 0)];
        var points = outline.Points;
        var start = _vertices.Count;
        foreach (var (along, inset) in rings)
        {
            var round = 0f;
            var scale = Mathf.Lerp(1, endScale, along / Math.Max(length, 1e-6f));
            for (var i = 0; i <= points.Count; i++)
            {
                var p = points[i % points.Count];
                if (i > 0) round += p.At.DistanceTo(points[i - 1].At);
                var at = (p.At - p.Normal * inset) * scale;
                var normal = right * p.Normal.X + up * p.Normal.Y;
                if (inset > 0) normal += axis * (along < length / 2 ? -1 : 1);
                Vertex(from + axis * along + right * at.X + up * at.Y, normal, new Vector2(round, along), Math.Max(p.Edge, inset > 0 ? 0.8f : 0));
            }
        }
        var stride = points.Count + 1;
        for (var ring = 0; ring + 1 < rings.Count; ring++)
            for (var i = 0; i < points.Count; i++)
            {
                if (!points[i].Joined) continue;
                var a = start + ring * stride + i;
                Quad(a, a + 1, a + 1 + stride, a + stride);
            }
        if (!caps) return;
        foreach (var end in new[] { 0, 1 })
        {
            var scale = end == 0 ? 1 : endScale;
            var middle = from + axis * (end == 0 ? 0 : length);
            var first = _vertices.Count;
            var ring = points.Where((p, i) => i == 0 || p.At != points[i - 1].At).Select(p => (p.At - p.Normal * bevel) * scale).ToArray();
            foreach (var p in ring) Vertex(middle + right * p.X + up * p.Y, axis * (end == 0 ? -1 : 1), p);
            var triangles = Geometry2D.TriangulatePolygon(ring);
            for (var i = 0; i + 2 < triangles.Length; i += 3) Triangle(first + triangles[i], first + triangles[i + 1], first + triangles[i + 2]);
        }
    }

    /// <summary>A box with bevelled edges, or a plain one without a bevel.</summary>
    public void Box(Vector3 middle, Vector3 size, float bevel = 0)
    {
        // Along the longest side, so that the texture runs that way.
        if (size.Y >= size.X && size.Y >= size.Z)
            Bar(Outline2D.Rectangle(size.X, size.Z, bevel), middle - new Vector3(0, size.Y / 2, 0), middle + new Vector3(0, size.Y / 2, 0), Vector3.Forward, bevel);
        else if (size.X >= size.Z)
            Bar(Outline2D.Rectangle(size.Z, size.Y, bevel), middle - new Vector3(size.X / 2, 0, 0), middle + new Vector3(size.X / 2, 0, 0), Vector3.Up, bevel);
        else
            Bar(Outline2D.Rectangle(size.X, size.Y, bevel), middle - new Vector3(0, 0, size.Z / 2), middle + new Vector3(0, 0, size.Z / 2), Vector3.Up, bevel);
    }

    /// <summary>A round rod or pipe through some points.</summary>
    public void Tube(IReadOnlyList<Vector3> path, float radius, int sides, bool caps = true, float endRadius = -1)
    {
        if (endRadius < 0) endRadius = radius;
        var start = _vertices.Count;
        var right = Vector3.Zero;
        var along = 0f;
        for (var i = 0; i < path.Count; i++)
        {
            var axis = ((i + 1 < path.Count ? (path[i + 1] - path[i]).Normalized() : Vector3.Zero) + (i > 0 ? (path[i] - path[i - 1]).Normalized() : Vector3.Zero)).Normalized();
            // Carried along from point to point, so that the pipe does not twist.
            right = right == Vector3.Zero ? axis.Cross(Math.Abs(axis.Y) > 0.9f ? Vector3.Right : Vector3.Up).Normalized() : (right - axis * axis.Dot(right)).Normalized();
            var up = right.Cross(axis);
            if (i > 0) along += path[i].DistanceTo(path[i - 1]);
            var r = Mathf.Lerp(radius, endRadius, (float)i / Math.Max(1, path.Count - 1));
            for (var k = 0; k <= sides; k++)
            {
                var normal = right * Mathf.Cos(Mathf.Tau * k / sides) + up * Mathf.Sin(Mathf.Tau * k / sides);
                Vertex(path[i] + normal * r, normal, new Vector2(Mathf.Tau * radius * k / sides, along));
            }
        }
        var stride = sides + 1;
        for (var i = 0; i + 1 < path.Count; i++)
            for (var k = 0; k < sides; k++)
            {
                var a = start + i * stride + k;
                Quad(a, a + 1, a + 1 + stride, a + stride);
            }
        if (!caps) return;
        Disc(path[0], path[0] - path[1], radius, sides);
        Disc(path[^1], path[^1] - path[^2], endRadius, sides);
    }

    public void Disc(Vector3 middle, Vector3 normal, float radius, int sides)
    {
        normal = normal.Normalized();
        var right = normal.Cross(Math.Abs(normal.Y) > 0.9f ? Vector3.Right : Vector3.Up).Normalized();
        var up = right.Cross(normal);
        var centre = Vertex(middle, normal, Vector2.Zero);
        for (var k = 0; k <= sides; k++)
        {
            var p = Vector2.FromAngle(Mathf.Tau * k / sides) * radius;
            Vertex(middle + right * p.X + up * p.Y, normal, p);
            if (k > 0) Triangle(centre, centre + k, centre + k + 1);
        }
    }

    /// <summary>Something turned on a lathe.</summary>
    /// <param name="profile">X is the radius, Y the distance along the axis.</param>
    public void Lathe(Vector3 from, Vector3 axis, IReadOnlyList<Vector2> profile, int sides)
    {
        axis = axis.Normalized();
        var right = axis.Cross(Math.Abs(axis.Y) > 0.9f ? Vector3.Right : Vector3.Up).Normalized();
        var up = right.Cross(axis);
        var start = _vertices.Count;
        for (var i = 0; i < profile.Count; i++)
        {
            var d = profile[Math.Min(i + 1, profile.Count - 1)] - profile[Math.Max(i - 1, 0)];
            var slope = new Vector2(d.Y, -d.X).Normalized();
            for (var k = 0; k <= sides; k++)
            {
                var out2 = right * Mathf.Cos(Mathf.Tau * k / sides) + up * Mathf.Sin(Mathf.Tau * k / sides);
                Vertex(from + axis * profile[i].Y + out2 * profile[i].X, out2 * slope.X + axis * slope.Y, new Vector2((float)k / sides * 0.3f, profile[i].Y));
            }
        }
        for (var i = 0; i + 1 < profile.Count; i++)
            for (var k = 0; k < sides; k++)
            {
                var a = start + i * (sides + 1) + k;
                Quad(a, a + 1, a + 2 + sides, a + 1 + sides);
            }
    }
}
