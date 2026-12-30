using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Weltgleis.Core.Network;
using Weltgleis.Core.Terrain;
using Weltgleis.Game.Models;

namespace Weltgleis.Game;

/// <summary>Bridges that carry roads and paths, as plain decks with low walls.</summary>
public partial class RoadBridgeView : Node3D
{
    private const float SeenFrom = 2500, Thickness = 0.8f, Parapet = 1, ParapetWidth = 0.25f, AbutmentLength = 1; // m
    private const float AboveGround = 0.12f; // m, like the roads that lead up to it

    private static readonly Color Concrete = Skins.With(new(0.55f, 0.54f, 0.5f), Finish.Concrete);

    public RoadBridgeView(RoadLayout roads, TerrainShaper shaper)
    {
        foreach (var (road, cuts) in roads.Bridges) Add(road, cuts, roads, shaper);
    }

    private void Add(Road road, IReadOnlyList<BridgeCut> cuts, RoadLayout roads, TerrainShaper shaper)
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
        // Walls that carry both ends, down to the ground.
        foreach (var (end, next) in new[] { (cuts[0], cuts[1]), (cuts[^1], cuts[^2]) })
        {
            var inwards = (next.Middle - end.Middle) * (1 / Math.Max((next.Middle - end.Middle).Length, 1e-9));
            var place = end.Middle + inwards * (AbutmentLength / 2);
            var bottom = shaper.Height(place.X, place.Z) - 0.5;
            var height = end.Height + AboveGround - Thickness / 2 - bottom;
            if (height < Thickness || roads.IsOnTrack(place)) continue;
            var basis = new Basis(Vector3.Up, (float)Math.Atan2(-inwards.Z, inwards.X));
            mesh.Box(new Transform3D(basis, new Vector3((float)(place.X - centre.X), (float)(bottom + height / 2), (float)(place.Z - centre.Z))),
                Vector3.Zero, new Vector3(AbutmentLength, (float)height, (float)road.Width), Concrete);
        }
        AddChild(new MeshInstance3D
        {
            Mesh = mesh.ToMesh(),
            Position = new Vector3((float)centre.X, 0, (float)centre.Z),
            VisibilityRangeEnd = Graphics.Seen(SeenFrom),
        });
    }
}
