using System.Collections.Generic;
using System.Linq;
using Godot;
using Weltgleis.Core.Network;

namespace Weltgleis.Game;

/// <summary>Draws masts and beams as boxes and wires as lines, in tiles so that distant parts can be skipped.</summary>
public partial class CatenaryView : Node3D
{
    private const double Tile = 400;
    private const float SeesMasts = 3000, SeesWires = 1200; // m

    /// <summary>Makes the nodes tile by tile and returns how far it is, from 0 to 1.</summary>
    public IEnumerable<double> Build(CatenaryLayout layout)
    {
        var steel = Draw.Material(new Color(0.45f, 0.48f, 0.5f), 0.6f);
        foreach (var _ in Boxes(layout.Masts, 0.26f, steel)) yield return 0.2;
        foreach (var _ in Boxes(layout.Beams, 0.11f, steel)) yield return 0.5;

        var copper = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.12f, 0.11f, 0.1f),
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        };
        foreach (var tile in ByTile(layout.Wires))
        {
            var lines = new SurfaceTool();
            lines.Begin(Mesh.PrimitiveType.Lines);
            lines.SetMaterial(copper);
            foreach (var wire in tile)
            {
                lines.AddVertex(ToVector(wire.From));
                lines.AddVertex(ToVector(wire.To));
            }
            AddChild(new MeshInstance3D { Mesh = lines.Commit(), VisibilityRangeEnd = SeesWires });
            yield return 0.8;
        }
    }

    /// <summary>Returns something after each tile, only to let others work in between.</summary>
    private IEnumerable<bool> Boxes(IEnumerable<Strut> struts, float thickness, Material material)
    {
        foreach (var tile in ByTile(struts))
        {
            var mesh = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                Mesh = new BoxMesh { Size = Vector3.One, Material = material },
                InstanceCount = tile.Count(),
            };
            var i = 0;
            foreach (var strut in tile) mesh.SetInstanceTransform(i++, Between(ToVector(strut.From), ToVector(strut.To), thickness));
            AddChild(new MultiMeshInstance3D { Multimesh = mesh, VisibilityRangeEnd = SeesMasts });
            yield return true;
        }
    }

    /// <summary>Stretches a unit box from one point to another.</summary>
    public static Transform3D Between(Vector3 from, Vector3 to, float thickness)
    {
        var along = to - from;
        var up = Mathf.Abs(along.Normalized().Y) > 0.99f ? Vector3.Right : Vector3.Up;
        var basis = Basis.LookingAt(along, up);
        return new Transform3D(new Basis(basis.X * thickness, basis.Y * thickness, basis.Z * along.Length()), (from + to) / 2);
    }

    private static IEnumerable<IGrouping<(int, int), Strut>> ByTile(IEnumerable<Strut> struts) =>
        struts.GroupBy(s => ((int)System.Math.Floor(s.From.X / Tile), (int)System.Math.Floor(s.From.Z / Tile)));

    private static Vector3 ToVector(Position p) => new((float)p.X, (float)p.Y, (float)p.Z);
}
