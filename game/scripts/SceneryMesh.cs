using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Weltgleis.Core.Network;
using Weltgleis.Core.Terrain;

namespace Weltgleis.Game;

/// <summary>
/// Placeholder houses, trees and ground colours for a tile of the landscape: a house is a box with a roof on it, a
/// tree a few triangles. The computing is safe in the background, the nodes are made on the main thread.
/// </summary>
internal static class SceneryMesh
{
    /// <summary>What a tile has besides its ground. Trees are the raw content of a MultiMesh for each kind.</summary>
    public sealed record Computed(TerrainView.Shape? Houses, TerrainView.Shape? Roads, IReadOnlyList<(PlantKind Kind, int Count, float[] Buffer)> Plants);

    private const float HousesSeenFrom = 2500, TreesSeenFrom = 2500, BushesSeenFrom = 400;
    private const int Numbers = 16;             // for each tree: a transform of 3 x 4 and a colour
    private const float Foundation = 1.5f;      // m that walls reach into the ground, because it is never quite level
    private const float Eaves = 0.35f;          // m that a roof reaches over the walls

    private static readonly Color[] Walls =
    [
        new(0.86f, 0.83f, 0.76f), new(0.8f, 0.76f, 0.66f), new(0.9f, 0.89f, 0.86f), new(0.55f, 0.3f, 0.23f),
        new(0.62f, 0.38f, 0.29f), new(0.78f, 0.71f, 0.56f), new(0.7f, 0.7f, 0.68f),
    ];
    private static readonly Color[] Roofs = [new(0.5f, 0.21f, 0.15f), new(0.42f, 0.19f, 0.14f), new(0.25f, 0.24f, 0.25f), new(0.34f, 0.25f, 0.2f)];
    private static readonly Color Industrial = new(0.62f, 0.64f, 0.66f), Tar = new(0.33f, 0.33f, 0.34f), Stone = new(0.6f, 0.56f, 0.49f);

    // ---- Ground

    /// <summary>The colour of the ground, blended between the cells of the land cover around it.</summary>
    /// <param name="normal">Steep banks show more earth than what grows there.</param>
    /// <param name="far">Seen from so far away that a wood is a green area, because its trees are not drawn.</param>
    public static Color GroundColour(Planting planting, double x, double z, Vector3 normal, bool far)
    {
        var bare = Mathf.Clamp((1 - normal.Y) * 8, 0, 1);
        const double cell = 10;
        var (fx, fz) = (x / cell - 0.5, z / cell - 0.5);
        var (i, j) = (Math.Floor(fx), Math.Floor(fz));
        Color At(double column, double row)
        {
            var cover = planting.CoverAt((column + 0.5) * cell, (row + 0.5) * cell);
            var wood = cover is LandCover.BroadleafForest or LandCover.MixedForest or LandCover.ConiferForest or LandCover.Scrub;
            return far && wood ? Treetops : ColourOf(cover).Lerp(Earth, bare);
        }
        var (tx, tz) = ((float)(fx - i), (float)(fz - j));
        return At(i, j).Lerp(At(i + 1, j), tx).Lerp(At(i, j + 1).Lerp(At(i + 1, j + 1), tx), tz);
    }

    private static readonly Color Treetops = new(0.2f, 0.31f, 0.13f), Earth = new(0.34f, 0.29f, 0.19f);

    private static Color ColourOf(LandCover cover) => cover switch
    {
        LandCover.Field => new(0.45f, 0.41f, 0.23f),
        LandCover.BroadleafForest or LandCover.MixedForest => new(0.17f, 0.21f, 0.1f),
        LandCover.ConiferForest => new(0.16f, 0.17f, 0.09f),
        LandCover.Scrub => new(0.22f, 0.29f, 0.14f),
        LandCover.Heath => new(0.38f, 0.3f, 0.24f),
        LandCover.Wetland => new(0.25f, 0.31f, 0.19f),
        LandCover.Park => new(0.27f, 0.43f, 0.18f),
        LandCover.Gardens => new(0.29f, 0.37f, 0.18f),
        LandCover.Orchard => new(0.28f, 0.4f, 0.17f),
        LandCover.Vineyard => new(0.37f, 0.38f, 0.19f),
        LandCover.Town => new(0.36f, 0.39f, 0.3f),
        LandCover.Works => new(0.42f, 0.41f, 0.39f),
        LandCover.Sand => new(0.78f, 0.7f, 0.5f),
        LandCover.Rock => new(0.46f, 0.43f, 0.39f),
        _ => new(0.24f, 0.36f, 0.16f),
    };

    public static Color ColourOf(RoadSurface surface) => surface switch
    {
        RoadSurface.Asphalt => new(0.24f, 0.24f, 0.25f),
        RoadSurface.Gravel => new(0.46f, 0.42f, 0.34f),
        _ => new(0.5f, 0.48f, 0.43f),
    };

    // ---- What stands on it

    /// <param name="minX">The north-western corner of the tile. The meshes are made around its middle.</param>
    /// <param name="height">Height of the drawn ground at a place in the tile or right beside it.</param>
    /// <param name="isWater">Where nothing grows.</param>
    public static Computed Compute(Planting planting, double minX, double minZ, double size, Func<double, double, double> height,
        Func<double, double, bool> isWater)
    {
        var (cx, cz) = (minX + size / 2, minZ + size / 2);
        double Ground(double x, double z) => height(Math.Clamp(x, minX, minX + size), Math.Clamp(z, minZ, minZ + size));

        var houses = new Builder();
        foreach (var building in planting.Buildings(minX, minZ, size)) AddHouse(houses, building, cx, cz, Ground);

        var roads = new Builder();
        foreach (var piece in planting.Roads(minX, minZ, size)) AddRoad(roads, piece, cx, cz, height);

        var plants = new List<(PlantKind, int, float[])>();
        foreach (var kind in planting.Plants(minX, minZ, size).Where(p => !isWater(p.X, p.Z)).GroupBy(p => p.Kind))
        {
            var all = kind.ToList();
            var buffer = new float[all.Count * Numbers];
            for (var i = 0; i < all.Count; i++)
            {
                var plant = all[i];
                var (sin, cos) = Math.SinCos(plant.Turn);
                var tall = plant.Height;
                // Bushes are as wide as they are high; of trees, some are slimmer than others.
                var wide = kind.Key switch { PlantKind.Bush => tall, PlantKind.Conifer => tall * 0.36, _ => tall * (0.5 + 0.15 * plant.Shade) };
                var light = 0.75 + 0.5 * plant.Shade;
                ReadOnlySpan<double> numbers =
                [
                    cos * wide, 0, sin * wide, plant.X - cx,
                    0, tall, 0, height(plant.X, plant.Z) - 0.2,
                    -sin * wide, 0, cos * wide, plant.Z - cz,
                    light, light, light * (0.85 + 0.3 * plant.Shade), 1,
                ];
                for (var k = 0; k < Numbers; k++) buffer[i * Numbers + k] = (float)numbers[k];
            }
            plants.Add((kind.Key, all.Count, buffer));
        }
        return new(houses.IsEmpty ? null : houses.ToShape(), roads.IsEmpty ? null : roads.ToShape(), plants);
    }

    private static void AddRoad(Builder to, RoadPiece piece, double cx, double cz, Func<double, double, double> ground)
    {
        // Where they meet, the larger one is on top.
        var over = piece.Surface switch { RoadSurface.Asphalt => 0.12, RoadSurface.Gravel => 0.1, _ => 0.08 };
        Vector3 On(Point p) => new((float)(p.X - cx), (float)(ground(p.X, p.Z) + over), (float)(p.Z - cz));
        if (piece.IsRamp)
        {
            // On the way to a bridge, with walls down to the ground where there is no bank.
            Vector3 At(Point p, double y) => new((float)(p.X - cx), (float)y, (float)(p.Z - cz));
            Vector3 Up(Point p, double road) => At(p, road + over);
            Vector3 Down(Point p, double road) => At(p, Math.Min(ground(p.X, p.Z), road) - 0.3);
            to.Quad(Up(piece.LeftA, piece.HeightA), Up(piece.RightA, piece.HeightA), Up(piece.RightB, piece.HeightB), Up(piece.LeftB, piece.HeightB), ColourOf(piece.Surface));
            to.Quad(Down(piece.LeftA, piece.HeightA), Up(piece.LeftA, piece.HeightA), Up(piece.LeftB, piece.HeightB), Down(piece.LeftB, piece.HeightB), Stone);
            to.Quad(Down(piece.RightB, piece.HeightB), Up(piece.RightB, piece.HeightB), Up(piece.RightA, piece.HeightA), Down(piece.RightA, piece.HeightA), Stone);
            return;
        }
        // The middle follows the ground as well, or a hump would show through a wide road.
        var (middleA, middleB) = (On((piece.LeftA + piece.RightA) * 0.5), On((piece.LeftB + piece.RightB) * 0.5));
        to.Quad(On(piece.LeftA), middleA, middleB, On(piece.LeftB), ColourOf(piece.Surface));
        to.Quad(middleA, On(piece.RightA), On(piece.RightB), middleB, ColourOf(piece.Surface));
    }

    private static void AddHouse(Builder to, Building b, double cx, double cz, Func<double, double, double> ground)
    {
        var (sin, cos) = Math.SinCos(b.Turn);
        (double X, double Z) Place(double along, double across) => (b.X + along * cos - across * sin, b.Z + along * sin + across * cos);
        var (halfWidth, halfDepth) = (b.Width / 2, b.Depth / 2);
        var heights = new[] { (-1, -1), (1, -1), (1, 1), (-1, 1), (0, 0) }
            .Select(c => Place(c.Item1 * halfWidth, c.Item2 * halfDepth)).Select(p => ground(p.X, p.Z)).ToList();
        // On a slope the lower side shows more wall.
        var (foot, top) = (heights.Min() - Foundation, (heights.Min() + heights.Max()) / 2 + b.Height);
        Vector3 At(double along, double across, double y)
        {
            var (x, z) = Place(along, across);
            return new((float)(x - cx), (float)y, (float)(z - cz));
        }

        var (column, row) = ((int)Math.Floor(b.X * 3), (int)Math.Floor(b.Z * 3));
        var look = Planting.Random(column, row, 20);
        var shade = 0.88f + 0.2f * (float)Planting.Random(column, row, 21);
        var wall = (b.Use switch
        {
            BuildingUse.Hall => Industrial,
            BuildingUse.Church => Stone,
            _ => Walls[(int)(look * Walls.Length)],
        }) * shade;
        var roof = (b.Roof > 0 ? Roofs[(int)(look * 7 % 1 * Roofs.Length)] : Tar) * shade;

        void Box(double u0, double u1, double v0, double v1, double low, double high, Color sides, Color? lid)
        {
            var (a, d, e, f) = ((u0, v0), (u1, v0), (u1, v1), (u0, v1));
            foreach (var (p, q) in new[] { (a, d), (d, e), (e, f), (f, a) })
                to.Quad(At(q.Item1, q.Item2, low), At(p.Item1, p.Item2, low), At(p.Item1, p.Item2, high), At(q.Item1, q.Item2, high), sides);
            if (lid is { } colour) to.Quad(At(u0, v1, high), At(u1, v1, high), At(u1, v0, high), At(u0, v0, high), colour);
        }
        void Gable(double u0, double u1, double low, double high)
        {
            var (u2, u3, v) = (u0 - Eaves, u1 + Eaves, halfDepth + Eaves);
            var eaves = low - Eaves * (high - low) / Math.Max(halfDepth, 0.1);
            to.Quad(At(u2, v, eaves), At(u3, v, eaves), At(u3, 0, high), At(u2, 0, high), roof);
            to.Quad(At(u3, -v, eaves), At(u2, -v, eaves), At(u2, 0, high), At(u3, 0, high), roof);
            to.Triangle(At(u1, halfDepth, low), At(u1, -halfDepth, low), At(u1, 0, high), wall);
            to.Triangle(At(u0, -halfDepth, low), At(u0, halfDepth, low), At(u0, 0, high), wall);
        }

        Box(-halfWidth, halfWidth, -halfDepth, halfDepth, foot, top, wall, b.Roof > 0 ? null : roof);
        if (b.Roof > 0) Gable(-halfWidth, halfWidth, top, top + b.Roof);
        if (b.Use != BuildingUse.Church || b.Width < 12) return;
        // Churches get a tower at one end.
        var side = Math.Min(halfDepth * 0.8, 4);
        var (start, up) = (-halfWidth - side, top + b.Roof + 8);
        Box(start, start + 2 * side, -side, side, foot, up, wall, null);
        var tip = At(start + side, 0, up + 4 * side);
        var corners = new[] { At(start, -side, up), At(start + 2 * side, -side, up), At(start + 2 * side, side, up), At(start, side, up) };
        for (var i = 0; i < 4; i++) to.Triangle(corners[(i + 1) % 4], corners[i], tip, roof);
    }

    /// <summary>Makes the nodes of a tile.</summary>
    public static void Show(Node3D parent, Computed computed, Vector3 centre)
    {
        if (computed.Houses is { } houses)
            parent.AddChild(new MeshInstance3D { Mesh = TerrainView.Mesh(houses, Models.Painted), Position = centre, VisibilityRangeEnd = HousesSeenFrom });
        if (computed.Roads is { } roads)
            parent.AddChild(new MeshInstance3D
            {
                Mesh = TerrainView.Mesh(roads, Models.Painted),
                Position = centre,
                VisibilityRangeEnd = TerrainView.FarAway, // the coarse ground further out would show through
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
        foreach (var (kind, count, buffer) in computed.Plants)
            parent.AddChild(new MultiMeshInstance3D
            {
                Multimesh = new MultiMesh
                {
                    TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                    UseColors = true,
                    Mesh = Models.Of[kind],
                    InstanceCount = count,
                    Buffer = buffer,
                },
                Position = centre,
                VisibilityRangeEnd = kind == PlantKind.Bush ? BushesSeenFrom : TreesSeenFrom,
                CastShadow = kind == PlantKind.Bush ? GeometryInstance3D.ShadowCastingSetting.Off : GeometryInstance3D.ShadowCastingSetting.On,
            });
    }

    /// <summary>
    /// Plants, one metre high and one metre wide. In a class of their own, so that they are made when the first tile is
    /// shown and not in the background.
    /// </summary>
    private static class Models
    {
        private static readonly Color Bark = new(0.3f, 0.23f, 0.17f), Leaves = new(0.24f, 0.38f, 0.13f), Needles = new(0.12f, 0.25f, 0.13f);

        public static readonly StandardMaterial3D Painted = new() { VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Roughness = 0.95f };

        public static readonly Dictionary<PlantKind, ArrayMesh> Of = new()
        {
            [PlantKind.Broadleaf] = Make(model =>
            {
                Cone(model, 4, 0.05f, 0, 0.45f, Bark);
                Ball(model, new Vector3(0, 0.62f, 0), new Vector3(0.5f, 0.38f, 0.5f), Leaves);
            }),
            [PlantKind.Conifer] = Make(model =>
            {
                Cone(model, 3, 0.05f, 0, 0.3f, Bark);
                Cone(model, 6, 0.5f, 0.14f, 0.72f, Needles);
                Cone(model, 6, 0.34f, 0.48f, 1, Needles);
            }),
            [PlantKind.Bush] = Make(model => Ball(model, new Vector3(0, 0.4f, 0), new Vector3(0.55f, 0.6f, 0.55f), Leaves)),
        };

        private static ArrayMesh Make(Action<Builder> build)
        {
            var model = new Builder();
            build(model);
            return TerrainView.Mesh(model.ToShape(), Painted);
        }

        private static void Cone(Builder to, int sides, float radius, float low, float high, Color colour)
        {
            Vector3 Corner(int i) => new(radius * Mathf.Cos(Mathf.Tau * i / sides), low, radius * Mathf.Sin(Mathf.Tau * i / sides));
            for (var i = 0; i < sides; i++) to.Triangle(Corner(i + 1), Corner(i), new Vector3(0, high, 0), colour);
        }

        /// <summary>A rough ball of 20 triangles, darker below.</summary>
        private static void Ball(Builder to, Vector3 middle, Vector3 radius, Color colour)
        {
            const int sides = 5;
            Vector3 Ring(int i, float y, float half) => new(Mathf.Cos(Mathf.Tau * (i + half) / sides) * 0.894f, y, Mathf.Sin(Mathf.Tau * (i + half) / sides) * 0.894f);
            void Face(Vector3 a, Vector3 b, Vector3 c)
            {
                var light = 0.72f + 0.28f * ((a.Y + b.Y + c.Y) / 3 + 1) / 2;
                to.Triangle(middle + a * radius, middle + b * radius, middle + c * radius, colour * light);
            }
            for (var i = 0; i < sides; i++)
            {
                var (a, b, c, d) = (Ring(i, 0.447f, 0), Ring(i + 1, 0.447f, 0), Ring(i, -0.447f, 0.5f), Ring(i + 1, -0.447f, 0.5f));
                Face(b, a, Vector3.Up);
                Face(b, c, a);
                Face(d, c, b);
                Face(c, d, Vector3.Down);
            }
        }
    }

    /// <summary>A plant one metre high and one metre wide.</summary>
    public static ArrayMesh Plant(PlantKind kind) => Models.Of[kind];

    /// <summary>Collects flat faces. Corners go counterclockwise as seen from outside.</summary>
    public sealed class Builder
    {
        private readonly List<Vector3> _vertices = [], _normals = [];
        private readonly List<Color> _colours = [];
        private readonly List<int> _indices = [];

        public bool IsEmpty => _vertices.Count == 0;

        public void Triangle(Vector3 a, Vector3 b, Vector3 c, Color colour) => Face([a, b, c], colour);
        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color colour) => Face([a, b, c, d], colour);

        /// <summary>A box in a place of its own.</summary>
        public void Box(Transform3D place, Vector3 middle, Vector3 size, Color colour)
        {
            Vector3 At(int x, int y, int z) => place * (middle + new Vector3(x, y, z) * size / 2);
            Quad(At(-1, 1, 1), At(1, 1, 1), At(1, 1, -1), At(-1, 1, -1), colour);
            Quad(At(-1, -1, -1), At(1, -1, -1), At(1, -1, 1), At(-1, -1, 1), colour);
            Quad(At(-1, -1, 1), At(1, -1, 1), At(1, 1, 1), At(-1, 1, 1), colour);
            Quad(At(1, -1, -1), At(-1, -1, -1), At(-1, 1, -1), At(1, 1, -1), colour);
            Quad(At(1, -1, 1), At(1, -1, -1), At(1, 1, -1), At(1, 1, 1), colour);
            Quad(At(-1, -1, -1), At(-1, -1, 1), At(-1, 1, 1), At(-1, 1, -1), colour);
        }

        private void Face(ReadOnlySpan<Vector3> corners, Color colour)
        {
            var first = _vertices.Count;
            var normal = (corners[1] - corners[0]).Cross(corners[2] - corners[0]).Normalized();
            foreach (var corner in corners)
            {
                _vertices.Add(corner);
                _normals.Add(normal);
                _colours.Add(colour with { A = 1 });
            }
            // Godot draws the side from which the corners go clockwise.
            for (var i = 2; i < corners.Length; i++) _indices.AddRange([first, first + i, first + i - 1]);
        }

        public ArrayMesh ToMesh() => TerrainView.Mesh(ToShape(), Models.Painted);

        public TerrainView.Shape ToShape() => new([.. _vertices], [.. _normals], [.. _colours], [.. _indices]);
    }
}
