using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Weltgleis.Core.Track;

namespace Weltgleis.Game;

/// <summary>The content of a piece of track. Made in the background; only handing it to the graphics card is not.</summary>
/// <param name="Sleepers">One 3x4 matrix per sleeper, row by row, as a MultiMesh takes them.</param>
internal sealed record TrackPiece(Vector3 Centre, Vector3[] Bed, Vector3[] BedNormals, Vector3[] Rails, Vector3[] RailNormals,
    float[] Sleepers);

/// <summary>Rails, sleepers, ballast and sky: the placeholder look shared by all lines.</summary>
internal static class TrackMesh
{
    public const float Ground = -0.9f;
    private const int PieceLength = 100;                      // poses
    private const float SeesSleepers = 900, SeesTrack = 4000; // m, further away they are not drawn

    private static readonly StandardMaterial3D Ballast = TwoSided(new Color(0.33f, 0.29f, 0.25f), 1);
    private static readonly StandardMaterial3D Steel = TwoSided(new Color(0.45f, 0.36f, 0.3f), 0.4f);
    private static readonly BoxMesh Sleeper =
        new() { Size = new Vector3(2.6f, 0.16f, 0.26f), Material = Draw.Material(new Color(0.55f, 0.53f, 0.5f)) };

    private static StandardMaterial3D TwoSided(Color colour, float roughness)
    {
        var material = Draw.Material(colour, roughness);
        material.CullMode = BaseMaterial3D.CullModeEnum.Disabled;
        return material;
    }

    /// <summary>Sky and sun, and a flat ground for lines without terrain.</summary>
    public static void AddScenery(Node3D parent, bool flatGround)
    {
        parent.AddChild(new WorldEnvironment
        {
            Environment = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.Sky,
                Sky = new Sky { SkyMaterial = new ProceduralSkyMaterial() },
                TonemapMode = Godot.Environment.ToneMapper.Filmic,
                FogEnabled = true,
                FogDensity = 0.00025f,
                FogLightColor = new Color(0.66f, 0.68f, 0.72f),
                FogSkyAffect = 0,
            },
        });
        parent.AddChild(new DirectionalLight3D
        {
            RotationDegrees = new Vector3(-50, 35, 0),
            ShadowEnabled = true,
            DirectionalShadowMaxDistance = 300,
        });
        if (!flatGround) return;
        parent.AddChild(new MeshInstance3D
        {
            Mesh = new PlaneMesh { Size = new Vector2(12000, 12000), Material = Draw.Material(new Color(0.24f, 0.36f, 0.16f)) },
            Position = new Vector3(0, Ground, 0),
        });
    }

    /// <summary>
    /// The track running through the poses, in pieces that can be drawn or left out one by one. Without terrain the
    /// ballast reaches down to the flat ground as an embankment, otherwise it is a low bed that the terrain carries.
    /// </summary>
    public static IEnumerable<TrackPiece> Compute(IReadOnlyList<TrackPose> poses, bool toFlatGround)
    {
        var nextSleeper = 0f;
        for (var first = 0; first + 1 < poses.Count; first += PieceLength)
        {
            var last = Math.Min(first + PieceLength, poses.Count - 1);
            var middle = poses[(first + last) / 2];
            var centre = new Vector3((float)middle.X, (float)middle.Y, (float)middle.Z);
            var (bed, rails, sleepers) = (new Faces(), new Faces(), new List<float>());
            for (var i = first; i < last; i++)
            {
                var (from, to) = (Draw.ToTransform(poses[i]), Draw.ToTransform(poses[i + 1]));
                (from.Origin, to.Origin) = (from.Origin - centre, to.Origin - centre);
                AddStep(from, to, Ground - centre.Y, toFlatGround, bed, rails);

                var length = from.Origin.DistanceTo(to.Origin);
                for (; nextSleeper < length; nextSleeper += 0.6f)
                {
                    var basis = from.Basis.Slerp(to.Basis, nextSleeper / length);
                    var at = from.Origin.Lerp(to.Origin, nextSleeper / length) - basis.Y * 0.26f;
                    sleepers.AddRange([basis.X.X, basis.Y.X, basis.Z.X, at.X, basis.X.Y, basis.Y.Y, basis.Z.Y, at.Y,
                        basis.X.Z, basis.Y.Z, basis.Z.Z, at.Z]);
                }
                nextSleeper -= length;
            }
            yield return new TrackPiece(centre, [.. bed.Vertices], [.. bed.Normals], [.. rails.Vertices], [.. rails.Normals],
                [.. sleepers]);
        }
    }

    private static void AddStep(Transform3D from, Transform3D to, float ground, bool toFlatGround, Faces bed, Faces rails)
    {
        // Ballast and embankment down to the ground.
        var (top, toeA, toeB) = (toFlatGround ? 2.6f : 1.9f, 3.0f, 3.0f);
        if (toFlatGround) toeA = 2.6f + 1.5f * (from.Origin.Y - ground);
        if (toFlatGround) toeB = 2.6f + 1.5f * (to.Origin.Y - ground);
        bed.Quad(from * new Vector3(-top, -0.35f, 0), to * new Vector3(-top, -0.35f, 0),
            to * new Vector3(top, -0.35f, 0), from * new Vector3(top, -0.35f, 0));
        foreach (var side in new[] { -1f, 1f })
        {
            var topA = from * new Vector3(side * top, -0.35f, 0);
            var topB = to * new Vector3(side * top, -0.35f, 0);
            var footA = toFlatGround
                ? from * new Vector3(side * toeA, 0, 0) with { Y = ground }
                : from * new Vector3(side * toeA, -1.0f, 0);
            var footB = toFlatGround
                ? to * new Vector3(side * toeB, 0, 0) with { Y = ground }
                : to * new Vector3(side * toeB, -1.0f, 0);
            if (side > 0) bed.Quad(topA, topB, footB, footA);
            else bed.Quad(footA, footB, topB, topA);
        }
        // Rails: standard gauge, top of rail at height 0.
        foreach (var x in new[] { -0.7525f, 0.7525f })
        {
            Vector3 A(float dx, float y) => from * new Vector3(x + dx, y, 0);
            Vector3 B(float dx, float y) => to * new Vector3(x + dx, y, 0);
            rails.Quad(A(-0.035f, 0), B(-0.035f, 0), B(0.035f, 0), A(0.035f, 0));
            rails.Quad(A(-0.035f, -0.17f), B(-0.035f, -0.17f), B(-0.035f, 0), A(-0.035f, 0));
            rails.Quad(A(0.035f, 0), B(0.035f, 0), B(0.035f, -0.17f), A(0.035f, -0.17f));
        }
    }

    public static void Add(Node3D parent, TrackPiece piece)
    {
        parent.AddChild(Instance(piece.Bed, piece.BedNormals, Ballast, piece.Centre));
        parent.AddChild(Instance(piece.Rails, piece.RailNormals, Steel, piece.Centre));
        if (piece.Sleepers.Length == 0) return;
        parent.AddChild(new MultiMeshInstance3D
        {
            Multimesh = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                Mesh = Sleeper,
                InstanceCount = piece.Sleepers.Length / 12,
                Buffer = piece.Sleepers,
            },
            Position = piece.Centre,
            VisibilityRangeEnd = SeesSleepers,
        });
    }

    /// <summary>A yellow "H" board to the right of the track: stop with the front here.</summary>
    public static Node3D StopBoard(Node3D parent)
    {
        var board = new Node3D();
        parent.AddChild(board);
        Draw.Box(board, new Vector3(0.08f, 2.4f, 0.08f), new Vector3(2.4f, 1.2f, 0), Draw.Material(Colors.DimGray));
        Draw.Box(board, new Vector3(0.9f, 0.9f, 0.06f), new Vector3(2.4f, 2.6f, 0), Draw.Material(Colors.Yellow));
        board.AddChild(new Label3D
        {
            Text = "H",
            FontSize = 160,
            Modulate = Colors.Black,
            Position = new Vector3(2.4f, 2.6f, 0.05f),
        });
        return board;
    }

    private static MeshInstance3D Instance(Vector3[] vertices, Vector3[] normals, Material material, Vector3 centre)
    {
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices;
        arrays[(int)Mesh.ArrayType.Normal] = normals;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        mesh.SurfaceSetMaterial(0, material);
        return new MeshInstance3D { Mesh = mesh, Position = centre, VisibilityRangeEnd = SeesTrack };
    }

    /// <summary>Flat faces; a front is seen clockwise.</summary>
    private sealed class Faces
    {
        public List<Vector3> Vertices { get; } = [];
        public List<Vector3> Normals { get; } = [];

        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            var normal = (c - a).Cross(b - a).Normalized();
            Vertices.AddRange([a, b, c, a, c, d]);
            Normals.AddRange(Enumerable.Repeat(normal, 6));
        }
    }
}
