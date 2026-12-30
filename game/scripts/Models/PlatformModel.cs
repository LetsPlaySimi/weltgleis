using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Weltgleis.Core.Looks;
using Weltgleis.Core.Network;

namespace Weltgleis.Game.Models;

/// <summary>
/// The body of a platform: the paving, the edge stones that reach over the wall, and the wall. The lines and joints are drawn by
/// paving.gdshader.
/// </summary>
internal static class PlatformModel
{
    /// <summary>A cut through the platform, from the edge at the track to the back.</summary>
    /// <param name="Track">Whether trains stop here, so that the edge has its lines.</param>
    public readonly record struct Cut(Vector3 Edge, Vector3 Back, bool Track = true);

    // Metres, from photos.
    private const float StoneWidth = 0.4f, StoneHeight = 0.16f, Overhang = 0.07f, Bevel = 0.012f, Below = 1;

    /// <param name="cuts">In the scene, at the height of the surface. The first is the start of the platform.</param>
    /// <param name="surface">Where a point of the scene is on the globe.</param>
    public static (Vector3 Centre, ModelBuilder.Shape Shape) Compute(IReadOnlyList<Cut> cuts, float height, Func<Vector3, (double East, double North)> surface)
    {
        var centre = cuts[cuts.Count / 2].Edge;
        var origin = surface(cuts[0].Edge);
        var (east, north) = (SurfaceGrid.WholePeriods(origin.East), SurfaceGrid.WholePeriods(origin.North));
        var end = surface(cuts[^1].Edge);
        var alongEast = Math.Abs(end.East - origin.East) > Math.Abs(end.North - origin.North);
        // The stones lie where they lie, whichever end of the platform comes first.
        var (dx, dy) = (end.East - origin.East, end.North - origin.North);
        var (axisX, axisY) = (dx / Math.Max(Math.Sqrt(dx * dx + dy * dy), 1e-6), dy / Math.Max(Math.Sqrt(dx * dx + dy * dy), 1e-6));
        var sense = alongEast ? Math.Sign(axisX) : Math.Sign(axisY);
        var phase = (float)(sense * ((origin.East - east) * axisX + (origin.North - north) * axisY));
        var (vertices, normals, uvs, uvs2, colours, indices) = (new List<Vector3>(), new List<Vector3>(), new List<Vector2>(), new List<Vector2>(), new List<Color>(), new List<int>());

        // Strips along the platform: across and down from the edge, and the V of the texture, for both sides of each.
        (Vector2 From, Vector2 To, float V0, float V1, float Zone)[] strips =
        [
            (new(-1, 0), new(StoneWidth, 0), -1, StoneWidth, 0),
            (new(StoneWidth, 0), new(Bevel, 0), StoneWidth, Bevel, 0.5f),
            (new(Bevel, 0), new(0, -Bevel), Bevel, 0, 0.5f),
            (new(0, -Bevel), new(0, -StoneHeight), 0, 0, 0.5f),
            (new(0, -StoneHeight), new(Overhang, -StoneHeight), 0, 0, 0.5f),
            (new(Overhang, -StoneHeight), new(Overhang, -height - Below), StoneHeight, height + Below, 1),
            (new(-1, 0), new(-1, -height - Below), 0, height + Below, 1),
        ];
        foreach (var strip in strips)
        {
            var along = 0f;
            for (var i = 0; i < cuts.Count; i++)
            {
                if (i > 0) along += cuts[i].Edge.DistanceTo(cuts[i - 1].Edge);
                var ahead = (cuts[Math.Min(i + 1, cuts.Count - 1)].Edge - cuts[Math.Max(i - 1, 0)].Edge).Normalized();
                var width = (cuts[i].Back - cuts[i].Edge) with { Y = 0 };
                var inwards = width.Normalized();
                Vector3 At(Vector2 p) => p.X < 0 ? cuts[i].Back + new Vector3(0, p.Y, 0) : cuts[i].Edge + inwards * p.X + new Vector3(0, p.Y, 0);
                var (a, b) = (At(strip.From), At(strip.To));
                var normal = ahead.Cross(b - a).Normalized();
                // Upwards, or away from the platform.
                if (strip.To.X < 0) normal = inwards;
                else if (normal.Dot(Vector3.Up - inwards) < 0 && strip.From.Y >= -Bevel || strip.From.Y < -Bevel && normal.Dot(-inwards) < 0 && Math.Abs(normal.Y) < 0.5f) normal = -normal;
                foreach (var (p, v) in new[] { (a, strip.V0 < 0 ? width.Length() : strip.V0), (b, strip.V1) })
                {
                    var globe = surface(p);
                    vertices.Add(p - centre);
                    normals.Add(normal);
                    uvs.Add(new(phase + sense * along, v));
                    // Upright faces have no extent on the globe, so they use the height and the direction that the platform follows.
                    uvs2.Add(strip.To.Y < -Bevel ? new((float)(alongEast ? globe.East - east : globe.North - north), p.Y) : new((float)(globe.East - east), (float)(globe.North - north)));
                    colours.Add(new(strip.Zone, cuts[i].Track ? 1 : 0, 0));
                }
                if (i == 0) continue;
                var n = vertices.Count;
                Face(n - 4, n - 3, n - 1);
                Face(n - 4, n - 1, n - 2);
            }
        }
        foreach (var (cut, next) in new[] { (cuts[0], cuts[1]), (cuts[^1], cuts[^2]) })
        {
            var inwards = ((cut.Back - cut.Edge) with { Y = 0 }).Normalized();
            var normal = ((cut.Edge - next.Edge) with { Y = 0 }).Normalized();
            foreach (var p in new[] { cut.Edge + inwards * Overhang, cut.Back })
                foreach (var down in new[] { 0, height + Below })
                {
                    var globe = surface(p);
                    vertices.Add(p - centre + new Vector3(0, -down, 0));
                    normals.Add(normal);
                    uvs.Add(new(p.DistanceTo(cut.Edge), down));
                    uvs2.Add(new((float)(alongEast ? globe.North - north : globe.East - east), p.Y - down));
                    colours.Add(new(1, 0, 0));
                }
            var n = vertices.Count;
            Face(n - 4, n - 3, n - 1);
            Face(n - 4, n - 1, n - 2);
        }
        return (centre, new([.. vertices], [.. normals], [.. uvs], [.. uvs2], [.. colours], new byte[vertices.Count * 4], [.. indices]));

        void Face(int a, int b, int c)
        {
            if ((vertices[b] - vertices[a]).Cross(vertices[c] - vertices[a]).Dot(normals[a]) > 0) (b, c) = (c, b);
            indices.AddRange([a, b, c]);
        }
    }

    /// <summary>A cut through a whole platform. Track says on which sides trains stop.</summary>
    public readonly record struct Section(Vector3 Left, Vector3 Right, bool LeftTrack, bool RightTrack);

    /// <summary>
    /// Shows a platform as two halves. Each has its joints and lines from its own edge, and they meet in the middle.
    /// </summary>
    /// <param name="site">The node at the origin of the sections.</param>
    /// <param name="own">A colour that somebody has chosen instead of those of the station.</param>
    public static void Add(Node3D site, Position origin, IReadOnlyList<Section> sections, float height, GeoFrame frame, StationCharacter station, PlatformLook style, double seed, Color? own = null)
    {
        foreach (var right in new[] { false, true })
        {
            var half = sections.Select(s => new Cut(right ? s.Right : s.Left, (s.Left + s.Right) / 2, right ? s.RightTrack : s.LeftTrack)).ToList();
            var (middle, shape) = Compute(half, height, p => frame.Surface(new(p.X + origin.X, p.Z + origin.Z)));
            var body = new MeshInstance3D { Mesh = shape.ToMesh(Materials.Of("paving")), Position = middle, VisibilityRangeEnd = Graphics.Seen(2500) };
            Dress(body, station, style, seed);
            if (own is { } colour)
                foreach (var tint in new[] { "tint_a", "tint_b" }) body.SetInstanceShaderParameter(tint, colour);
            site.AddChild(body);
        }
    }

    /// <summary>Hands the character of the station to the shader.</summary>
    public static void Dress(MeshInstance3D mesh, StationCharacter station, PlatformLook style, double seed)
    {
        var paving = style.Pavings[station.Paving];
        var pattern = paving.Pattern switch { "asphalt" => 0, "bond" => 1, _ => 2 };
        var state = station.Surroundings;
        // Vectors, because Godot takes a Color for sRGB and converts it.
        mesh.SetInstanceShaderParameter("look", new Vector4((float)seed, (float)state.Dirt, (float)state.Decay, (float)station.PavingColour));
        mesh.SetInstanceShaderParameter("stone", new Vector4((float)paving.Length, (float)paving.Width, pattern, (float)paving.Joint));
        var first = (int)(station.PavingColour * paving.Colours.Length) % paving.Colours.Length;
        mesh.SetInstanceShaderParameter("tint_a", new Color(paving.Colours[first]));
        mesh.SetInstanceShaderParameter("tint_b", new Color(paving.Colours[(first + 1) % paving.Colours.Length]));
        // The line at the edge is everywhere. The second one is where passengers wait behind it when trains pass.
        var waiting = style.WaitingLine;
        mesh.SetInstanceShaderParameter("lines", new Vector4((float)style.EdgeLine, (float)(waiting?.Distance ?? 0), (float)(waiting?.Width ?? 0), station.Marking < style.Hatched ? 1 : 0));
        mesh.SetInstanceShaderParameter("guide", station.Upkeep == Upkeep.Tidy ? new Vector2((float)(waiting?.Distance ?? 0.8) + 0.25f, 0.3f) : Vector2.Zero);
    }
}
