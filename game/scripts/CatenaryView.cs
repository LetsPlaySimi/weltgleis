using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Weltgleis.Core.Looks;
using Weltgleis.Core.Network;
using Weltgleis.Game.Models;

namespace Weltgleis.Game;

/// <summary>
/// The overhead line in tiles, so that distant parts can be skipped: either as detailed models, or with boxes for masts and beams and
/// lines for wires.
/// </summary>
public partial class CatenaryView : Node3D
{
    private const double Tile = 400;
    private const float SeesMasts = 3000, SeesWires = 1200; // m

    /// <summary>Everything about the detailed models that can be computed beforehand.</summary>
    internal sealed record Plan(List<LodBatch> Batches, List<(Vector3 Middle, ModelBuilder Wires)> Wires, List<NearLabels.Words> Numbers);

    /// <summary>Chooses a model for every mast and computes the wires. Meant for the background.</summary>
    internal static Plan Prepare(CatenaryLayout layout, GeoFrame frame, MastStyle[] styles)
    {
        var (batches, numbers) = (new Dictionary<(int, int), LodBatch>(), new List<NearLabels.Words>());
        LodBatch BatchAt(Point at)
        {
            var key = ((int)Math.Floor(at.X / Tile), (int)Math.Floor(at.Z / Tile));
            if (!batches.TryGetValue(key, out var batch)) batches[key] = batch = new((key.Item1 + 0.5) * Tile, (key.Item2 + 0.5) * Tile);
            return batch;
        }
        Vector4 LookAt(Point at) => LodBatch.ToLook(Condition.Of(frame.At(at), frame.AlongLine(at)));
        // Models have their track on the side of -X.
        static Transform3D Turned(Point away, Vector3 origin)
        {
            var x = new Vector3((float)away.X, 0, (float)away.Z).Normalized();
            return new(new Basis(x, Vector3.Up, x.Cross(Vector3.Up)), origin);
        }

        foreach (var mast in layout.Stands)
        {
            var batch = BatchAt(mast.At);
            var kind = MastModel.KindFor(frame.At(mast.At), styles);
            var place = Turned(mast.Towards * -1, new((float)(mast.At.X - batch.X), (float)mast.Rail, (float)(mast.At.Z - batch.Z)));
            batch.Add(kind, place, LookAt(mast.At));
            // Real plates have the kilometre above and a number below, which the map does not know. These here only grow along the line.
            var (east, north) = frame.Surface(mast.At);
            var metres = Math.Abs(north + 0.37 * east);
            var number = (int)(metres % 1000 / Catenary.Spacing) * 2 + (mast.Towards.X + 0.01 * mast.Towards.Z > 0 ? 1 : 2);
            var inScene = place with { Origin = new((float)mast.At.X, (float)mast.Rail, (float)mast.At.Z) };
            foreach (var plate in MastModel.Plates(kind)) numbers.Add(new(inScene * plate, $"{(int)(metres / 1000) % 100}\n{number}", 0.0019f));
        }
        foreach (var arm in layout.Arms)
        {
            var side = Math.Sign(arm.Root);
            var right = new Point(-arm.Forward.Z, arm.Forward.X);
            var (at, batch) = (arm.At + right * arm.Root, BatchAt(arm.At));
            batch.Add(MastModel.ArmFor(frame.At(at), arm.Stagger * side, arm.Hanging),
                Turned(right * side, new((float)(at.X - batch.X), (float)arm.Rail, (float)(at.Z - batch.Z))), LookAt(at));
        }
        foreach (var portal in layout.Portals)
        {
            var batch = BatchAt(portal.From);
            Vector3 End(Point p) => new((float)(p.X - batch.X), (float)(portal.Rail + Catenary.PortalHeight), (float)(p.Z - batch.Z));
            MastModel.AddBeam(batch, End(portal.From), End(portal.To), LookAt(portal.From));
        }

        var wires = ByTile(layout.Wires).AsParallel().Select(tile =>
        {
            var shapes = new ModelBuilder();
            var (x, z) = ((tile.Key.Item1 + 0.5) * Tile, (tile.Key.Item2 + 0.5) * Tile);
            Vector3 At(Position p) => new((float)(p.X - x), (float)p.Y, (float)(p.Z - z));
            foreach (var wire in tile) WireModel.Add(shapes, At(wire.From), At(wire.To), (float)wire.Across);
            return (new Vector3((float)x, 0, (float)z), shapes);
        }).ToList();
        return new([.. batches.Values], wires, numbers);
    }

    /// <summary>Makes the nodes of the detailed models step by step.</summary>
    internal IEnumerable<double> Build(Plan plan, LodField field)
    {
        foreach (var batch in plan.Batches)
        {
            field.Show(batch);
            yield return 0.3;
        }
        foreach (var (middle, wires) in plan.Wires)
        {
            var node = WireModel.ToNode(wires);
            (node.Position, node.VisibilityRangeEnd) = (middle, SeesWires);
            AddChild(node);
            yield return 0.8;
        }
        var labels = new NearLabels();
        foreach (var words in plan.Numbers) labels.Add(words);
        AddChild(labels);
    }

    /// <summary>Makes the nodes of the plain look tile by tile and returns how far it is, from 0 to 1.</summary>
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
