using System.Numerics;
using Weltgleis.Core.Geometry;

namespace Weltgleis.Core.Tests.Geometry;

public class SharpEdgesTests
{
    /// <summary>Faces with four corners, each with corners of its own like in the meshes of the game.</summary>
    private static List<(Vector3 From, Vector3 To)> Edges(params Vector3[][] quads)
    {
        var (corners, triangles) = (new List<Vector3>(), new List<int>());
        foreach (var quad in quads)
        {
            var first = corners.Count;
            corners.AddRange(quad);
            triangles.AddRange([first, first + 1, first + 2, first, first + 2, first + 3]);
        }
        return SharpEdges.Of(corners, triangles);
    }

    [Fact]
    public void A_box_has_twelve_edges_and_no_diagonals()
    {
        static Vector3 V(int x, int y, int z) => new(x, y, z);
        var edges = Edges(
            [V(0, 0, 0), V(0, 1, 0), V(1, 1, 0), V(1, 0, 0)], [V(0, 0, 1), V(1, 0, 1), V(1, 1, 1), V(0, 1, 1)],
            [V(0, 0, 0), V(0, 0, 1), V(0, 1, 1), V(0, 1, 0)], [V(1, 0, 0), V(1, 1, 0), V(1, 1, 1), V(1, 0, 1)],
            [V(0, 0, 0), V(1, 0, 0), V(1, 0, 1), V(0, 0, 1)], [V(0, 1, 0), V(0, 1, 1), V(1, 1, 1), V(1, 1, 0)]);
        Assert.Equal(12, edges.Count);
        Assert.All(edges, e => Assert.Equal(1, (e.To - e.From).Length(), 5));
    }

    [Theory]
    [InlineData(0, 6)]     // a flat strip of two pieces: only the rim
    [InlineData(0.05, 6)]  // a slight bend, like a platform in a curve
    [InlineData(1, 7)]     // a clear fold
    public void Only_a_clear_fold_is_an_edge(float rise, int expected) => Assert.Equal(expected, Edges(
        [new(0, 0, 0), new(0, 0, 1), new(1, 0, 1), new(1, 0, 0)],
        [new(1, 0, 0), new(1, 0, 1), new(2, rise, 1), new(2, rise, 0)]).Count);

    [Fact]
    public void Faces_without_area_are_left_out() => Assert.Empty(SharpEdges.Of([Vector3.Zero, Vector3.UnitX, Vector3.UnitX * 2], [0, 1, 2]));
}
