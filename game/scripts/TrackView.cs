using System;
using System.Linq;
using Godot;
using Weltgleis.Core.Track;

namespace Weltgleis.Game;

/// <summary>Placeholder picture of the test track: rails, sleepers, embankment, stop boards, sky.</summary>
public partial class TrackView : Node3D
{
    private const float Ground = -0.9f;
    private const double Step = 2;

    public TrackView(TrackLayout track)
    {
        var sky = new Sky { SkyMaterial = new ProceduralSkyMaterial() };
        AddChild(new WorldEnvironment
        {
            Environment = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.Sky,
                Sky = sky,
                TonemapMode = Godot.Environment.ToneMapper.Filmic,
            },
        });
        AddChild(new DirectionalLight3D
        {
            RotationDegrees = new Vector3(-50, 35, 0),
            ShadowEnabled = true,
            DirectionalShadowMaxDistance = 200,
        });
        AddChild(new MeshInstance3D
        {
            Mesh = new PlaneMesh { Size = new Vector2(8000, 8000), Material = Draw.Material(new Color(0.24f, 0.36f, 0.16f)) },
            Position = new Vector3(0, Ground, 0),
        });

        foreach (var path in new[] { track.Common, track.Main, track.Diverging }) AddPath(path);

        foreach (var (path, distance) in StopBoards(track))
        {
            var board = new Node3D { Transform = Draw.ToTransform(path.PoseAt(distance)) };
            AddChild(board);
            Draw.Box(board, new Vector3(0.08f, 2.4f, 0.08f), new Vector3(2.4f, 1.2f, 0), Draw.Material(Colors.DimGray));
            Draw.Box(board, new Vector3(0.9f, 0.9f, 0.06f), new Vector3(2.4f, 2.6f, 0), Draw.Material(Colors.Yellow));
            board.AddChild(new Label3D
            {
                Text = "H",
                FontSize = 160,
                Modulate = Colors.Black,
                Position = new Vector3(2.4f, 2.6f, 0.05f),
            });
        }
    }

    private static (TrackPath Path, double Distance)[] StopBoards(TrackLayout t) =>
        [(t.Common, 600), (t.Common, t.SwitchPosition - 60), (t.Main, t.Main.To - 20), (t.Diverging, t.Diverging.To - 20)];

    /// <summary>The distance of the next stop board on the route that is currently set.</summary>
    public static double NextStop(TrackLayout track, double front)
    {
        var branch = track.SwitchDiverging ? track.Diverging : track.Main;
        var ahead = StopBoards(track)
            .Where(b => (b.Path == track.Common || b.Path == branch) && b.Distance > front - 20)
            .Select(b => b.Distance);
        return ahead.DefaultIfEmpty(branch.To - 20).Min();
    }

    private void AddPath(TrackPath path)
    {
        var bed = new SurfaceTool();
        var rails = new SurfaceTool();
        bed.Begin(Mesh.PrimitiveType.Triangles);
        rails.Begin(Mesh.PrimitiveType.Triangles);

        var length = path.To - path.From;
        var steps = (int)Math.Ceiling(length / Step);
        for (var i = 0; i < steps; i++)
        {
            var a = path.PoseAt(path.From + i * length / steps);
            var b = path.PoseAt(path.From + (i + 1) * length / steps - 1e-6);
            var (from, to) = (Draw.ToTransform(a), Draw.ToTransform(b));
            // Ballast and embankment down to the ground.
            var toeA = 2.6f + 1.5f * ((float)a.Y - Ground);
            var toeB = 2.6f + 1.5f * ((float)b.Y - Ground);
            Quad(bed, from * new Vector3(-2.6f, -0.35f, 0), to * new Vector3(-2.6f, -0.35f, 0),
                to * new Vector3(2.6f, -0.35f, 0), from * new Vector3(2.6f, -0.35f, 0));
            foreach (var side in new[] { -1f, 1f })
            {
                var topA = from * new Vector3(side * 2.6f, -0.35f, 0);
                var topB = to * new Vector3(side * 2.6f, -0.35f, 0);
                var footA = from * new Vector3(side * toeA, 0, 0) with { Y = Ground };
                var footB = to * new Vector3(side * toeB, 0, 0) with { Y = Ground };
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
        }

        AddChild(Instance(bed, new Color(0.33f, 0.29f, 0.25f), 1));
        AddChild(Instance(rails, new Color(0.45f, 0.36f, 0.3f), 0.4f));

        var sleepers = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            Mesh = new BoxMesh { Size = new Vector3(2.6f, 0.16f, 0.26f), Material = Draw.Material(new Color(0.55f, 0.53f, 0.5f)) },
            InstanceCount = (int)(length / 0.6),
        };
        for (var i = 0; i < sleepers.InstanceCount; i++)
            sleepers.SetInstanceTransform(i,
                Draw.ToTransform(path.PoseAt(path.From + i * 0.6)).TranslatedLocal(new Vector3(0, -0.26f, 0)));
        AddChild(new MultiMeshInstance3D { Multimesh = sleepers });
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
