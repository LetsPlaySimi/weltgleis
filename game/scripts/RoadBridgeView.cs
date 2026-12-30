using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Weltgleis.Core.Network;
using Weltgleis.Core.Terrain;

namespace Weltgleis.Game;

/// <summary>Bridges that carry roads and paths, as plain decks with low walls.</summary>
public partial class RoadBridgeView : Node3D
{
    private const float SeenFrom = 2500, Thickness = 0.8f, Parapet = 1, ParapetWidth = 0.25f; // m
    private const float AboveGround = 0.12f; // m, like the roads that lead up to it

    private static readonly Color Concrete = new(0.55f, 0.54f, 0.5f);

    public RoadBridgeView(IEnumerable<Road> roads, TrackGraph graph, TerrainShaper shaper)
    {
        // The earthworks of the line may have cut into the end of a ramp; the road was there as measured.
        double Ground(double x, double z) => Math.Max(shaper.Ground(x, z), shaper.Height(x, z));
        foreach (var (road, cuts) in RoadLayout.Bridges(roads, graph, Ground))
            if (cuts.Count > 1) Add(road, cuts);
    }

    private void Add(Road road, IReadOnlyList<BridgeCut> cuts)
    {
        var centre = (cuts[cuts.Count / 2].Left + cuts[cuts.Count / 2].Right) * 0.5;
        var mesh = new SceneryMesh.Builder();
        var share = ParapetWidth / Math.Max(road.Width, 1);
        Vector3 At(BridgeCut cut, double across, double up)
        {
            var p = cut.Left + (cut.Right - cut.Left) * across;
            return new((float)(p.X - centre.X), (float)(cut.Height + AboveGround + up), (float)(p.Z - centre.Z));
        }
        foreach (var (a, b) in cuts.Zip(cuts.Skip(1)))
        {
            void Bar(double left, double right, double low, double high, Color top)
            {
                mesh.Quad(At(a, left, high), At(a, right, high), At(b, right, high), At(b, left, high), top);
                mesh.Quad(At(a, right, low), At(a, left, low), At(b, left, low), At(b, right, low), Concrete);
                mesh.Quad(At(a, left, low), At(a, left, high), At(b, left, high), At(b, left, low), Concrete);
                mesh.Quad(At(b, right, low), At(b, right, high), At(a, right, high), At(a, right, low), Concrete);
            }
            Bar(0, 1, -Thickness, 0, SceneryMesh.ColourOf(road.Surface));
            Bar(-share, 0, -Thickness, Parapet, Concrete);
            Bar(1, 1 + share, -Thickness, Parapet, Concrete);
        }
        AddChild(new MeshInstance3D
        {
            Mesh = mesh.ToMesh(),
            Position = new Vector3((float)centre.X, 0, (float)centre.Z),
            VisibilityRangeEnd = SeenFrom,
        });
    }
}
