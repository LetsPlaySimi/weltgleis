using System.Numerics;

namespace Weltgleis.Core.Geometry;

/// <summary>Finds the lines that somebody would draw to sketch a body: its corners and rims, but not where flat parts meet.</summary>
public static class SharpEdges
{
    private const float Flat = 0.9f;      // cosine of the angle, about 25 degrees, up to which two faces count as one
    private const float Together = 0.001f; // m, corners closer than this are the same

    /// <param name="triangles">Three corners for each triangle. Faces only have to touch, not to share corners.</param>
    public static List<(Vector3 From, Vector3 To)> Of(IReadOnlyList<Vector3> corners, IReadOnlyList<int> triangles)
    {
        var edges = new Dictionary<((int, int, int), (int, int, int)), (Vector3 From, Vector3 To, List<Vector3> Normals)>();
        for (var i = 0; i + 2 < triangles.Count; i += 3)
        {
            Vector3[] face = [corners[triangles[i]], corners[triangles[i + 1]], corners[triangles[i + 2]]];
            var normal = Vector3.Cross(face[1] - face[0], face[2] - face[0]);
            if (normal.Length() < 1e-9f) continue; // no area, so it is not seen
            normal = Vector3.Normalize(normal);
            for (var k = 0; k < 3; k++)
            {
                var (a, b) = (face[k], face[(k + 1) % 3]);
                var (from, to) = (Key(a), Key(b));
                if (from == to) continue;
                var key = from.CompareTo(to) < 0 ? (from, to) : (to, from);
                if (!edges.TryGetValue(key, out var edge)) edges[key] = edge = (a, b, []);
                edge.Normals.Add(normal);
            }
        }
        return [.. edges.Values.Where(e => e.Normals.Count == 1 || e.Normals.Any(n => Vector3.Dot(n, e.Normals[0]) < Flat)).Select(e => (e.From, e.To))];
    }

    private static (int, int, int) Key(Vector3 v) =>
        ((int)MathF.Round(v.X / Together), (int)MathF.Round(v.Y / Together), (int)MathF.Round(v.Z / Together));
}
