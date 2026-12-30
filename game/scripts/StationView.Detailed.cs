using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Weltgleis.Core.Looks;
using Weltgleis.Core.Network;
using Weltgleis.Core.Terrain;
using Weltgleis.Game.Models;

namespace Weltgleis.Game;

/// <summary>The detailed look of the platforms. Edges, heights and roofs are where they are in the plain one.</summary>
public partial class StationView
{
    private static readonly Color RoofSteel = new(0.4f, 0.46f, 0.45f);

    private readonly GeoFrame _frame = null!;

    private void AddDetailed(PlatformPiece piece)
    {
        var (platform, cuts) = (piece.Platform, piece.Cuts);
        var style = StationStyle.For(platform.Country, _styles);
        var look = LookStyle.For(platform.Country, Library.LoadLooks()).Platform;
        var height = SurfaceHeight(platform, style);
        var centre = cuts[cuts.Count / 2].Middle;
        // Platforms of one station belong together. Without a name the place decides, by the number of its first corner on the globe.
        var station = platform.Station.Length > 0 ? Variation.Of(platform.Station) : _frame.At(cuts[0].Middle);
        var character = StationCharacter.Of(station, [.. look.Pavings.Select(p => p.Weight)]);
        var site = new Node3D { Position = new Vector3((float)centre.X, 0, (float)centre.Z) };
        AddChild(site);

        Vector3 At(PlatformCut cut, double across, double up)
        {
            var p = cut.Left + (cut.Right - cut.Left) * across;
            return new((float)(p.X - centre.X), (float)(cut.LeftHeight + (cut.RightHeight - cut.LeftHeight) * across + height + up), (float)(p.Z - centre.Z));
        }

        PlatformModel.Add(site, new(centre.X, 0, centre.Z), [.. cuts.Select(c => new PlatformModel.Section(At(c, 0, 0), At(c, 1, 0), c.LeftTrack && c.Width >= 2, c.RightTrack && c.Width >= 2))],
            (float)height, _frame, character, look, station.Value(1));

        // ---- What stands on it
        var along = new double[cuts.Count];
        for (var i = 1; i < cuts.Count; i++) along[i] = along[i - 1] + (cuts[i].Middle - cuts[i - 1].Middle).Length;
        var length = along[^1];
        (PlatformCut Cut, Transform3D Place) Stand(double distance, double across)
        {
            var i = Math.Clamp(Array.FindIndex(along, s => s >= distance), 1, cuts.Count - 1);
            var cut = distance - along[i - 1] < along[i] - distance ? cuts[i - 1] : cuts[i];
            var direction = cuts[i].Middle - cuts[i - 1].Middle;
            return (cut, new Transform3D(new Basis(Vector3.Up, (float)Math.Atan2(-direction.Z, direction.X)), At(cut, across, 0)));
        }
        double Back(PlatformCut cut, double metres) => cut.LeftTrack == cut.RightTrack ? 0.5
            : cut.LeftTrack ? Math.Max(0.5, 1 - metres / cut.Width) : Math.Min(0.5, metres / cut.Width);

        var to = new ModelBuilder { Rail = (float)(cuts[cuts.Count / 2].LeftHeight + height) };
        var glass = new ModelBuilder();
        AddRoof(to, piece, At, along, Stand);
        if (!_covered.Contains((platform.Station, platform.Tracks)) && length > ShelterFrom)
        {
            var (cut, _) = Stand(length * 0.4, 0.5);
            var (_, place) = Stand(length * 0.4, Back(cut, 1.1));
            to.Place = glass.Place = place;
            Furniture.Shelter(to, glass, cut.RightTrack ? 1 : -1, 4, 1.3f, 2.4f, Furniture.RoofSheet);
        }
        to.Place = Transform3D.Identity;
        if (style.Sign is { } sign && platform.Station.Length > 0)
        {
            var count = Math.Max(1, (int)Math.Round(length / BetweenSigns));
            for (var i = 0; i < count; i++)
            {
                var distance = length * (i + 0.5) / count;
                var (cut, _) = Stand(distance, 0.5);
                AddDetailedSign(site, to, Stand(distance, Back(cut, 0.4)).Place, platform, sign);
            }
        }

        var state = character.Surroundings;
        var built = to.ToShape();
        if (built.Vertices.Length > 0)
        {
            var node = new MeshInstance3D { Mesh = built.ToMesh(Materials.Of("surface_long")), VisibilityRangeEnd = Graphics.Seen(SeenFrom) };
            node.SetInstanceShaderParameter("look", new Vector4((float)station.Value(2), (float)state.Dirt, (float)state.Decay, (float)station.Value(3)));
            site.AddChild(node);
        }
        var panes = glass.ToShape();
        if (panes.Vertices.Length > 0) site.AddChild(new MeshInstance3D { Mesh = panes.ToMesh(Furniture.Pane), VisibilityRangeEnd = Graphics.Seen(600), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
    }

    /// <summary>A flat roof of steel sheet with a deep edge, on posts in the middle that carry a beam and arms. Estimated from photos.</summary>
    private static void AddRoof(ModelBuilder to, PlatformPiece piece, Func<PlatformCut, double, double, Vector3> at, double[] along, Func<double, double, (PlatformCut, Transform3D)> stand)
    {
        var cuts = piece.Cuts;
        const float edge = 0.09f; // m, thickness of the edge
        for (var i = 1; i < cuts.Count; i++)
        {
            if (!piece.Covered[i - 1] || !piece.Covered[i]) continue;
            var (a, b) = (cuts[i - 1], cuts[i]);
            static double Inset(PlatformCut c) => Math.Min(0.4, RoofInset / c.Width);
            var (first, last) = (i == 1 || !piece.Covered[i - 2], i == cuts.Count - 1 || !piece.Covered[i + 1]);
            // Strips from edge to edge: the sheet above, the lining below, and the edges.
            void Face(Mat material, Color colour, Vector3 normal, (double Across, double Up) p, (double Across, double Up) q, float runs = 0.2f, float open = 1)
            {
                to.Use(material, colour, runs, open);
                Vector3 P(PlatformCut c, (double Across, double Up) s) => at(c, s.Across > 0.5 ? 1 - Inset(c) : s.Across < 0.5 ? Inset(c) : 0.5, s.Up);
                var (n0, n1) = ((float)along[i - 1], (float)along[i]);
                Vector2 Uv(PlatformCut c, (double Across, double Up) s, float n) => new((float)((s.Across - 0.5) * c.Width + s.Up), n);
                var outside = normal == Vector3.Right ? (at(a, 1, 0) - at(a, 0, 0)).Normalized() : normal == Vector3.Left ? (at(a, 0, 0) - at(a, 1, 0)).Normalized() : normal;
                to.Quad(to.Vertex(P(a, p), outside, Uv(a, p, n0)), to.Vertex(P(a, q), outside, Uv(a, q, n0)), to.Vertex(P(b, q), outside, Uv(b, q, n1)), to.Vertex(P(b, p), outside, Uv(b, p, n1)));
            }
            const double low = RoofHeight, high = RoofHeight + RoofThickness;
            Face(Mat.Zinc, Furniture.RoofSheet, Vector3.Up, (0, high), (1, high), 0.1f);
            Face(Mat.Paint, new(0.88f, 0.86f, 0.8f), Vector3.Down, (0, low + edge), (1, low + edge), 0.1f, 0.8f);
            Face(Mat.Paint, RoofSteel, Vector3.Left, (0, low), (0, high), 0.45f);
            Face(Mat.Paint, RoofSteel, Vector3.Right, (1, low), (1, high), 0.45f);
            // The inside of the edge, which hangs down a little.
            Face(Mat.Paint, RoofSteel, Vector3.Right, (0, low), (0, low + edge), 0.1f, 0.5f);
            Face(Mat.Paint, RoofSteel, Vector3.Left, (1, low), (1, low + edge), 0.1f, 0.5f);
            foreach (var (here, cut, other) in new[] { (first, a, b), (last, b, a) })
            {
                if (!here) continue;
                to.Use(Mat.Paint, RoofSteel, 0.45f);
                var out_ = (at(cut, 0.5, 0) - at(other, 0.5, 0)).Normalized();
                to.Quad(to.Vertex(at(cut, Inset(cut), low), out_, new(0, 0)), to.Vertex(at(cut, 1 - Inset(cut), low), out_, new((float)cut.Width, 0)),
                    to.Vertex(at(cut, 1 - Inset(cut), high), out_, new((float)cut.Width, 0.25f)), to.Vertex(at(cut, Inset(cut), high), out_, new(0, 0.25f)));
            }
            // The beam that runs from post to post.
            to.Use(Mat.Paint, RoofSteel, 0.3f, 0.5f);
            to.Bar(Outline2D.Rectangle(0.16f, 0.2f, 0.01f), at(a, 0.5, low + edge - 0.1), at(b, 0.5, low + edge - 0.1), Vector3.Up, caps: false);
            // Lighter ones that carry the sheet.
            foreach (var across in new[] { 0.22, 0.36, 0.64, 0.78 })
                to.Bar(Outline2D.Rectangle(0.07f, 0.1f), at(a, across, low + edge - 0.045), at(b, across, low + edge - 0.045), Vector3.Up, caps: false);
        }

        for (var s = BetweenPosts / 2; s < along[^1]; s += BetweenPosts)
        {
            var i = Math.Clamp(Array.FindIndex(along, a => a >= s), 0, cuts.Count - 1);
            if (!piece.Covered[i]) continue;
            var (cut, place) = stand(s, 0.5);
            to.Place = place;
            to.Use(Mat.Paint, RoofSteel, 0.45f);
            to.Tube([new(0, -0.02f, 0), new(0, RoofHeight, 0)], 0.11f, 14, caps: false);
            to.Box(new Vector3(0, 0.012f, 0), new Vector3(0.36f, 0.025f, 0.36f), 0.004f);
            var reach = (float)(cut.Width / 2 - RoofInset - 0.15);
            if (reach > 0.4f)
                foreach (var side in new[] { -1f, 1f })
                {
                    // An arm to each side, lower at the post.
                    to.Use(Mat.Paint, RoofSteel, 0.3f, 0.5f);
                    to.Bar(Outline2D.Rectangle(0.1f, 0.14f, 0.006f), new Vector3(0, RoofHeight - 0.06f, 0), new Vector3(0, RoofHeight + 0.01f, side * reach), Vector3.Up, endScale: 0.8f);
                }
        }
        to.Place = Transform3D.Identity;
    }

    private static void AddDetailedSign(Node3D site, ModelBuilder to, Transform3D place, Platform platform, SignStyle style)
    {
        var width = 0f;
        AddWords(site, place, platform, style, (middle, size, background) =>
        {
            to.Place = place;
            to.Use(Mat.Sheet, background, 0.12f);
            to.Box(new Vector3(0, middle, 0), new Vector3(size.X, size.Y, SignThickness), 0.012f);
            // A thin frame of metal around the sheet.
            to.Use(Mat.Aluminium, new(0.66f, 0.67f, 0.68f));
            foreach (var side in new[] { -1, 1 })
            {
                to.Box(new Vector3(0, middle + side * size.Y / 2, 0), new Vector3(size.X + 0.03f, 0.025f, SignThickness + 0.012f));
                to.Box(new Vector3(side * size.X / 2, middle, 0), new Vector3(0.025f, size.Y, SignThickness + 0.012f));
            }
            if (width == 0) width = size.X; // the name comes first
        });
        to.Use(Mat.Zinc, new(0.62f, 0.64f, 0.65f), 0.35f);
        foreach (var side in new[] { -1, 1 })
        {
            var x = side * (width / 2 - 0.15f);
            to.Tube([new(x, 0, 0), new(x, SignMiddle - SignHeight / 2, 0)], 0.034f, 10, caps: false);
            to.Box(new Vector3(x, 0.01f, 0), new Vector3(0.18f, 0.02f, 0.18f), 0.003f);
        }
        to.Place = Transform3D.Identity;
    }
}
