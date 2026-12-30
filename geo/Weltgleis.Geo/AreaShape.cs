using System.Text.Json;
using Weltgleis.Core.Network;

namespace Weltgleis.Geo;

/// <summary>
/// An area from OpenStreetMap as the edges of its rings, outer and inner ones together: a point belongs to it if it
/// lies inside an odd number of rings.
/// </summary>
internal sealed class AreaShape
{
    private readonly List<(Point A, Point B)> _edges;

    private AreaShape(List<(Point A, Point B)> edges, IReadOnlyList<Point> outline) => (_edges, Outline) = (edges, outline);

    /// <summary>The points of the outer rings.</summary>
    public IReadOnlyList<Point> Outline { get; }

    /// <summary>Reads a closed way or a multipolygon from an Overpass answer with "out geom"; null for anything else.</summary>
    public static AreaShape? Read(JsonElement element, Func<JsonElement, Point> project)
    {
        List<Point> Points(JsonElement geometry) =>
            geometry.EnumerateArray().Where(p => p.ValueKind == JsonValueKind.Object).Select(project).ToList();

        if (element.TryGetProperty("members", out var members))
        {
            var (edges, outline) = (new List<(Point, Point)>(), new List<Point>());
            foreach (var member in members.EnumerateArray())
            {
                if (!member.TryGetProperty("geometry", out var part)) continue;
                var points = Points(part);
                edges.AddRange(points.Zip(points.Skip(1)));
                if (!member.TryGetProperty("role", out var role) || role.GetString() != "inner") outline.AddRange(points);
            }
            return edges.Count > 2 ? new(edges, outline) : null;
        }
        if (!element.TryGetProperty("geometry", out var geometry)) return null;
        var ring = Points(geometry);
        // A way that does not close is only part of an outline.
        return ring.Count > 3 && (ring[0] - ring[^1]).Length < 0.5 ? new(ring.Zip(ring.Skip(1)).ToList(), ring) : null;
    }

    /// <summary>In square metres. Rings may run in either direction, so this counts the crossings along lines instead.</summary>
    public double Size()
    {
        var (low, high) = (_edges.Min(e => Math.Min(e.A.Z, e.B.Z)), _edges.Max(e => Math.Max(e.A.Z, e.B.Z)));
        if (high <= low) return 0;
        const int lines = 24;
        var step = (high - low) / lines;
        var width = 0.0;
        Scan(low + step / 2, step, lines, (_, from, to) => width += to - from);
        return width * step;
    }

    /// <summary>Calls back for every point of a grid that lies in the area, with its column and row.</summary>
    public void Fill(double minX, double minZ, double cell, int columns, int rows, Action<int, int> mark) =>
        Scan(minZ, cell, rows, (row, from, to) =>
        {
            for (var column = Math.Max(0, (int)Math.Ceiling((from - minX) / cell)); column < columns && minX + column * cell < to; column++)
                mark(column, row);
        });

    /// <summary>Where lines from west to east run through the area.</summary>
    private void Scan(double minZ, double step, int rows, Action<int, double, double> inside)
    {
        int Row(double z) => (int)Math.Clamp(Math.Ceiling((z - minZ) / step), 0, rows);
        var first = Row(_edges.Min(e => Math.Min(e.A.Z, e.B.Z)));
        var crossings = new List<double>[Math.Max(0, Row(_edges.Max(e => Math.Max(e.A.Z, e.B.Z))) - first + 1)];
        foreach (var (a, b) in _edges)
        {
            if (a.Z == b.Z) continue;
            var (low, high) = (Math.Min(a.Z, b.Z), Math.Max(a.Z, b.Z));
            for (var row = Row(low); row < rows; row++)
            {
                var z = minZ + row * step;
                if (z >= high) break;
                (crossings[row - first] ??= []).Add(a.X + (b.X - a.X) * (z - a.Z) / (b.Z - a.Z));
            }
        }
        for (var row = 0; row < crossings.Length; row++)
        {
            if (crossings[row] is not { } xs) continue;
            xs.Sort();
            for (var i = 0; i + 1 < xs.Count; i += 2) inside(first + row, xs[i], xs[i + 1]);
        }
    }
}
