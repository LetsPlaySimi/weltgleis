using System.Linq;
using Godot;
using Weltgleis.Core.Network;
using Weltgleis.Core.Terrain;

namespace Weltgleis.Game;

/// <summary>Tunnels as simple vaults with a portal at each end.</summary>
public partial class TunnelView : Node3D
{
    private const float HalfWidth = 3.2f, Wall = 4.6f, Crown = 6.7f, Floor = -0.7f;
    private const float Pillar = 7;

    private static readonly Color Lining = new(0.2f, 0.19f, 0.18f);
    private static readonly Color Stone = new(0.45f, 0.42f, 0.38f);

    // One half of the bore, from the middle of the floor round to the crown.
    private static readonly Vector2[] Vault =
        [new(0, Floor), new(HalfWidth, Floor), new(HalfWidth, Wall), new(2.4f, 5.9f), new(1.2f, 6.5f), new(0, Crown)];

    public TunnelView(TrackGraph graph, TerrainShaper shaper)
    {
        var layout = Tunnels.Build(graph);
        if (layout.Pieces.Count == 0) return;
        var surface = new SurfaceTool();
        surface.Begin(Mesh.PrimitiveType.Triangles);
        surface.SetMaterial(new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            VertexColorIsSrgb = true,
            Roughness = 1,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        });

        foreach (var piece in layout.Pieces)
            foreach (var side in new[] { 1, -1 })
            {
                var (from, sharedFrom) = Half(piece.A, side);
                var (to, sharedTo) = Half(piece.B, side);
                for (var i = 0; i + 1 < from.Length; i++)
                {
                    // Between two tracks in one bore there is no wall.
                    if (i == 1 && sharedFrom && sharedTo) continue;
                    Quad(surface, Lining, Place(piece.A, side, from[i]), Place(piece.B, side, to[i]),
                        Place(piece.B, side, to[i + 1]), Place(piece.A, side, from[i + 1]));
                }
            }
        foreach (var portal in layout.Portals) Portal(surface, shaper, portal);
        AddChild(new MeshInstance3D { Mesh = surface.Commit() });
    }

    private static (Vector2[] Points, bool Shared) Half(TunnelEnd end, int side)
    {
        if ((side > 0 ? end.SharedRight : end.SharedLeft) is not { } shared) return (Vault, false);
        // The same number of points, so that a vault can turn into a flat roof from one end to the other.
        // Overlapping the neighbour's half of the roof leaves no crack when the two tracks differ a little.
        var w = (float)shared + 0.25f;
        return ([new(0, Floor), new(w, Floor), new(w, Crown), new(w * 0.66f, Crown), new(w * 0.33f, Crown), new(0, Crown)], true);
    }

    private static Vector3 Place(TunnelEnd end, int side, Vector2 point) => new(
        (float)(end.At.X + end.Right.X * side * point.X),
        (float)end.Height + point.Y,
        (float)(end.At.Z + end.Right.Z * side * point.X));

    /// <summary>The stone face around the mouth, which also hides the opening in the terrain.</summary>
    private static void Portal(SurfaceTool surface, TerrainShaper shaper, TunnelPortal portal)
    {
        var mouth = portal.Mouth;
        var middle = ((mouth.SharedRight ?? 0) - (mouth.SharedLeft ?? 0));
        var behind = mouth.At + portal.Into * 4 + mouth.Right * middle;
        var top = Mathf.Clamp((float)(shaper.Ground(behind.X, behind.Z) - mouth.Height) + 1, 9, 18);

        foreach (var side in new[] { 1, -1 })
        {
            void Face(float ax, float ay, float bx, float by, float cx, float cy, float dx, float dy) =>
                Quad(surface, Stone, Place(mouth, side, new(ax, ay)), Place(mouth, side, new(bx, by)),
                    Place(mouth, side, new(cx, cy)), Place(mouth, side, new(dx, dy)));

            if ((side > 0 ? mouth.SharedRight : mouth.SharedLeft) is { } shared)
            {
                // The track alongside shares the portal: only the stone above, up to the middle between them.
                var w = (float)shared + 0.02f;
                Face(0, Crown, w, Crown, w, top, 0, top);
                continue;
            }
            Face(HalfWidth, Floor, Pillar, Floor, Pillar, top, HalfWidth, top);
            // The stone between the arch and a level line above its crown, then up to the top.
            foreach (var (p, q) in Vault.Skip(2).Zip(Vault.Skip(3)))
                Face(p.X, p.Y, p.X, Crown, q.X, Crown, q.X, q.Y);
            Face(0, Crown, HalfWidth, Crown, HalfWidth, top, 0, top);
        }
    }

    private static void Quad(SurfaceTool surface, Color colour, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
    {
        var normal = (c - a).Cross(b - a);
        if (normal.LengthSquared() < 1e-8f) normal = (d - a).Cross(b - a);
        if (normal.LengthSquared() < 1e-8f) return;
        foreach (var vertex in new[] { a, b, c, a, c, d })
        {
            surface.SetNormal(normal.Normalized());
            surface.SetColor(colour);
            surface.AddVertex(vertex);
        }
    }
}
