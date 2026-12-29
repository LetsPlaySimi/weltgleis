using System.Collections.Generic;
using System.Linq;
using Godot;
using Weltgleis.Core.Network;
using Weltgleis.Core.Terrain;

namespace Weltgleis.Game;

/// <summary>Plain bridges: a deck with low walls under every track that OpenStreetMap marks as on a bridge.</summary>
public partial class BridgeView : Node3D
{
    private const double PierSpacing = 25;

    public BridgeView(TrackGraph graph, TerrainShaper shaper)
    {
        var deck = new List<Transform3D>();
        var piers = new List<Transform3D>();
        var sincePier = 0.0;
        bool OnBridge(int point) => graph.Neighbours(point).Any(n => graph.Way(point, n).Bridge);
        var cells = Enumerable.Range(0, graph.Count).ToLookup(i => Cell(graph[i].X, graph[i].Z));
        bool TrackAt(Vector3 place)
        {
            var (x, z) = Cell(place.X, place.Z);
            return Enumerable.Range(x - 1, 3).Any(cx => Enumerable.Range(z - 1, 3).Any(cz => cells[(cx, cz)].Any(i =>
                new Vector2((float)graph[i].X - place.X, (float)graph[i].Z - place.Z).Length() < 2.4f
                && Mathf.Abs((float)graph.Height(i) - place.Y) < 2)));
        }

        for (var a = 0; a < graph.Count; a++)
        {
            foreach (var b in graph.Neighbours(a))
            {
                if (a > b || !graph.Way(a, b).Bridge) continue;
                var from = new Vector3((float)graph[a].X, (float)graph.Height(a), (float)graph[a].Z);
                var to = new Vector3((float)graph[b].X, (float)graph.Height(b), (float)graph[b].Z);
                var basis = Basis.LookingAt(to - from, Vector3.Up);
                var length = from.DistanceTo(to) + 0.2f;
                var middle = (from + to) / 2;
                void Part(float width, float height, float x, float y) => deck.Add(new Transform3D(
                    new Basis(basis.X * width, basis.Y * height, basis.Z * length), middle + basis.X * x + basis.Y * y));
                Part(5.4f, 0.6f, 0, -1.25f);
                // No parapet towards a neighbouring track: tracks side by side share one deck.
                foreach (var side in new[] { -2.75f, 2.75f })
                    if (!TrackAt(middle + basis.X * side))
                        Part(0.25f, 1.1f, side, -0.55f);

                sincePier += length;
                if (sincePier < PierSpacing) continue;
                var clearance = middle.Y - 1.5f - (float)shaper.Height(middle.X, middle.Z);
                if (clearance < 2) continue;
                piers.Add(new Transform3D(new Basis(basis.X * 3.5f, Vector3.Up * clearance, basis.Z * 1.2f),
                    middle + Vector3.Down * (1.5f + clearance / 2)));
                sincePier = 0;
            }
        }

        // Where a deck leaves solid ground, for a street passing under it, it rests on an abutment.
        bool Open(int point) => graph.Height(point) - shaper.Ground(graph[point].X, graph[point].Z) > 2.5;
        for (var a = 0; a < graph.Count; a++)
        {
            foreach (var b in graph.Neighbours(a))
            {
                if (a > b || Open(a) == Open(b) || !(OnBridge(a) || OnBridge(b))) continue;
                var (low, high) = Open(a) ? (a, b) : (b, a);
                var from = new Vector3((float)graph[high].X, (float)graph.Height(high), (float)graph[high].Z);
                var to = new Vector3((float)graph[low].X, (float)graph.Height(low), (float)graph[low].Z);
                var basis = Basis.LookingAt(to - from, Vector3.Up);
                var bottom = (float)shaper.Ground(to.X, to.Z) - 0.5f;
                var height = (from.Y + to.Y) / 2 - 1.5f - bottom;
                var at = ((from + to) / 2) with { Y = bottom + height / 2 };
                deck.Add(new Transform3D(new Basis(basis.X * 5.4f, Vector3.Up * height, basis.Z * 1.2f), at));
            }
        }

        var concrete = Draw.Material(new Color(0.55f, 0.54f, 0.5f), 0.9f);
        Add(deck, concrete);
        Add(piers, concrete);
    }

    private static (int, int) Cell(double x, double z) => ((int)System.Math.Floor(x / 10), (int)System.Math.Floor(z / 10));

    private void Add(List<Transform3D> boxes, Material material)
    {
        var mesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            Mesh = new BoxMesh { Size = Vector3.One, Material = material },
            InstanceCount = boxes.Count,
        };
        for (var i = 0; i < boxes.Count; i++) mesh.SetInstanceTransform(i, boxes[i]);
        AddChild(new MultiMeshInstance3D { Multimesh = mesh });
    }
}
