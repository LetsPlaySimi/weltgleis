using System;
using System.Linq;
using Godot;
using Weltgleis.Core.Network;

namespace Weltgleis.Game;

/// <summary>Answers whether a track runs through a place, for example whether another one lies beside a bridge.</summary>
internal sealed class TrackLookup(TrackGraph graph)
{
    private const double Size = 10;
    private readonly ILookup<(int, int), int> _cells =
        Enumerable.Range(0, graph.Count).ToLookup(i => Cell(graph[i].X, graph[i].Z));

    public bool TrackAt(Vector3 place, float radius = 2.4f)
    {
        var (x, z) = Cell(place.X, place.Z);
        return Enumerable.Range(x - 1, 3).Any(cx => Enumerable.Range(z - 1, 3).Any(cz => _cells[(cx, cz)].Any(i =>
            new Vector2((float)graph[i].X - place.X, (float)graph[i].Z - place.Z).Length() < radius
            && Mathf.Abs((float)graph.Height(i) - place.Y) < 2)));
    }

    private static (int, int) Cell(double x, double z) => ((int)Math.Floor(x / Size), (int)Math.Floor(z / Size));
}
