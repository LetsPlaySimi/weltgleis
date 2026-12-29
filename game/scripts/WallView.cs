using Godot;
using Weltgleis.Core.Network;

namespace Weltgleis.Game;

/// <summary>Retaining walls with the ledge of ground behind them.</summary>
public partial class WallView : Node3D
{
    private const float Ledge = 3.5f; // m, covers the step in the terrain mesh behind the wall

    private static readonly Color Masonry = new(0.43f, 0.37f, 0.33f);
    private static readonly Color Coping = new(0.6f, 0.58f, 0.54f);
    private static readonly Color Gravel = new(0.33f, 0.3f, 0.26f);
    private static readonly Color Meadow = new(0.24f, 0.36f, 0.16f);

    public WallView(WallData[] walls, double originHeight)
    {
        var material = new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            VertexColorIsSrgb = true,
            Roughness = 0.95f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        foreach (var wall in walls)
        {
            var surface = new SurfaceTool();
            surface.Begin(Mesh.PrimitiveType.Triangles);
            surface.SetMaterial(material);
            for (var i = 0; i + 1 < wall.Points.Length; i++)
                AddPiece(surface, wall.Cut, wall.Points[i], wall.Points[i + 1], originHeight,
                    first: i == 0, last: i + 2 == wall.Points.Length);
            AddChild(new MeshInstance3D { Mesh = surface.Commit() });
        }
    }

    private static void AddPiece(SurfaceTool surface, bool cut, double[] p, double[] q, double originHeight,
        bool first, bool last)
    {
        var along = new Vector3((float)(q[0] - p[0]), 0, (float)(q[1] - p[1]));
        if (along.LengthSquared() < 1e-6f) return;
        // To the right seen along the wall, which is away from the track.
        var outward = new Vector3(-along.Z, 0, along.X).Normalized();
        // The wall faces away from what it holds up: the street, or the cutting.
        var facing = cut ? -outward : outward;
        var behind = -facing * Ledge;

        Vector3 Foot(double[] w) => new((float)w[0], (float)(w[2] - originHeight) - 0.5f, (float)w[1]);
        Vector3 Top(double[] w) => new((float)w[0], (float)(w[3] - originHeight), (float)w[1]);
        var lip = Vector3.Up * 0.25f;
        var cover = Vector3.Up * 0.04f; // just above the ground, which would otherwise show through

        Quad(surface, facing, Masonry, Foot(p), Foot(q), Top(q) + lip, Top(p) + lip);
        Quad(surface, Vector3.Up, Coping, Top(p) + lip, Top(q) + lip, Top(q) + lip - facing * 0.45f,
            Top(p) + lip - facing * 0.45f);
        Quad(surface, -facing, Coping, Top(p), Top(q), Top(q) + lip - facing * 0.45f, Top(p) + lip - facing * 0.45f);
        Quad(surface, Vector3.Up, cut ? Meadow : Gravel, Top(p) + cover, Top(q) + cover, Top(q) + behind + cover,
            Top(p) + behind + cover);

        // Close the ends, for example where a street passes under the line.
        foreach (var (w, here, normal) in new[] { (p, first, -along), (q, last, along) })
            if (here)
                Quad(surface, normal.Normalized(), Masonry, Foot(w), Foot(w) + behind, Top(w) + behind, Top(w) + lip);
    }

    private static void Quad(SurfaceTool surface, Vector3 normal, Color colour, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
    {
        // Godot takes clockwise triangles as the front; a face seen from the back would be lit from the wrong side.
        var reversed = (c - a).Cross(b - a).Dot(normal) < 0;
        foreach (var vertex in reversed ? new[] { a, c, b, a, d, c } : new[] { a, b, c, a, c, d })
        {
            surface.SetNormal(normal);
            surface.SetColor(colour);
            surface.AddVertex(vertex);
        }
    }
}
