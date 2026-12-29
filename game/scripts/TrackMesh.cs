using System;
using System.Collections.Generic;
using Godot;
using Weltgleis.Core.Track;

namespace Weltgleis.Game;

/// <summary>Rails, sleepers, ballast and sky: the placeholder look shared by all lines.</summary>
internal static class TrackMesh
{
    public const float Ground = -0.9f;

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
    /// Adds one stretch of track running through the poses. Without terrain the ballast reaches down to the flat
    /// ground as an embankment, otherwise it is a low bed that the terrain carries.
    /// </summary>
    public static void AddPath(Node3D parent, IReadOnlyList<TrackPose> poses, bool toFlatGround)
    {
        var bed = new SurfaceTool();
        var rails = new SurfaceTool();
        bed.Begin(Mesh.PrimitiveType.Triangles);
        rails.Begin(Mesh.PrimitiveType.Triangles);
        var sleepers = new List<Transform3D>();
        var nextSleeper = 0f;

        for (var i = 0; i + 1 < poses.Count; i++)
        {
            var (from, to) = (Draw.ToTransform(poses[i]), Draw.ToTransform(poses[i + 1]));
            // Ballast and embankment down to the ground.
            var (top, toeA, toeB) = (toFlatGround ? 2.6f : 1.9f, 3.0f, 3.0f);
            if (toFlatGround) toeA = 2.6f + 1.5f * (from.Origin.Y - Ground);
            if (toFlatGround) toeB = 2.6f + 1.5f * (to.Origin.Y - Ground);
            Quad(bed, from * new Vector3(-top, -0.35f, 0), to * new Vector3(-top, -0.35f, 0),
                to * new Vector3(top, -0.35f, 0), from * new Vector3(top, -0.35f, 0));
            foreach (var side in new[] { -1f, 1f })
            {
                var topA = from * new Vector3(side * top, -0.35f, 0);
                var topB = to * new Vector3(side * top, -0.35f, 0);
                var footA = toFlatGround
                    ? from * new Vector3(side * toeA, 0, 0) with { Y = Ground }
                    : from * new Vector3(side * toeA, -1.0f, 0);
                var footB = toFlatGround
                    ? to * new Vector3(side * toeB, 0, 0) with { Y = Ground }
                    : to * new Vector3(side * toeB, -1.0f, 0);
                if (side > 0) Quad(bed, topA, topB, footB, footA);
                else Quad(bed, footA, footB, topB, topA);
            }
            // Rails: standard gauge, top of rail at height 0.
            foreach (var x in new[] { -0.7525f, 0.7525f })
            {
                Vector3 A(float dx, float y) => from * new Vector3(x + dx, y, 0);
                Vector3 B(float dx, float y) => to * new Vector3(x + dx, y, 0);
                Quad(rails, A(-0.035f, 0), B(-0.035f, 0), B(0.035f, 0), A(0.035f, 0));
                Quad(rails, A(-0.035f, -0.17f), B(-0.035f, -0.17f), B(-0.035f, 0), A(-0.035f, 0));
                Quad(rails, A(0.035f, 0), B(0.035f, 0), B(0.035f, -0.17f), A(0.035f, -0.17f));
            }

            var length = from.Origin.DistanceTo(to.Origin);
            for (; nextSleeper < length; nextSleeper += 0.6f)
            {
                var basis = from.Basis.Slerp(to.Basis, nextSleeper / length);
                var origin = from.Origin.Lerp(to.Origin, nextSleeper / length);
                sleepers.Add(new Transform3D(basis, origin).TranslatedLocal(new Vector3(0, -0.26f, 0)));
            }
            nextSleeper -= length;
        }

        parent.AddChild(Instance(bed, new Color(0.33f, 0.29f, 0.25f), 1));
        parent.AddChild(Instance(rails, new Color(0.45f, 0.36f, 0.3f), 0.4f));
        var multimesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            Mesh = new BoxMesh { Size = new Vector3(2.6f, 0.16f, 0.26f), Material = Draw.Material(new Color(0.55f, 0.53f, 0.5f)) },
            InstanceCount = sleepers.Count,
        };
        for (var i = 0; i < sleepers.Count; i++) multimesh.SetInstanceTransform(i, sleepers[i]);
        parent.AddChild(new MultiMeshInstance3D { Multimesh = multimesh });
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

    private static MeshInstance3D Instance(SurfaceTool tool, Color colour, float roughness)
    {
        tool.GenerateNormals();
        var material = Draw.Material(colour, roughness);
        material.CullMode = BaseMaterial3D.CullModeEnum.Disabled;
        tool.SetMaterial(material);
        return new MeshInstance3D { Mesh = tool.Commit() };
    }

    private static void Quad(SurfaceTool tool, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
    {
        foreach (var v in new[] { a, b, c, a, c, d }) tool.AddVertex(v);
    }
}
