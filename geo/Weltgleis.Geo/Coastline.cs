using System.Text.Json;
using Weltgleis.Core.Network;

namespace Weltgleis.Geo;

/// <summary>
/// The sea. OpenStreetMap does not draw it as an area but only its shore, with the water always on the right hand
/// side. So the squares beside the shore are known, and the others are filled in from there.
/// </summary>
public sealed class Coastline
{
    private readonly List<(Point A, Point B)> _shore = [];

    /// <summary>Reads the shore from the elements of an Overpass answer, or returns null if there is none.</summary>
    public static Coastline? FromElements(IEnumerable<JsonElement> elements, double originLatitude, double originLongitude)
    {
        var result = new Coastline();
        foreach (var way in elements.Where(e => OsmImporter.Type(e) == "way" && OsmImporter.Tag(e, "natural") == "coastline"))
        {
            if (!way.TryGetProperty("geometry", out var geometry)) continue;
            var points = geometry.EnumerateArray().Where(p => p.ValueKind == JsonValueKind.Object)
                .Select(p => WaterAreas.Project(p, originLatitude, originLongitude)).ToList();
            result._shore.AddRange(points.Zip(points.Skip(1)));
        }
        return result._shore.Count > 0 ? result : null;
    }

    /// <summary>Which corners of a grid are in the sea, row by row, or null if none is.</summary>
    /// <param name="isKnown">
    /// Whether the map is complete around a corner. Elsewhere a piece of shore may be missing, so the nearest known
    /// corner counts there.
    /// </param>
    public bool[]? Rasterize(double minX, double minZ, double cell, int columns, int rows, Func<int, int, bool> isKnown)
    {
        var sea = new bool?[columns * rows];
        var nearest = new float[sea.Length];
        Array.Fill(nearest, float.PositiveInfinity);
        // Links to the right and downwards that the shore cuts.
        var (cutRight, cutDown) = (new bool[sea.Length], new bool[sea.Length]);

        void Seed(int column, int row, double distance, bool water)
        {
            if (column < 0 || row < 0 || column >= columns || row >= rows || distance >= nearest[row * columns + column]) return;
            nearest[row * columns + column] = (float)distance;
            sea[row * columns + column] = water;
        }

        foreach (var (a, b) in _shore)
        {
            // Along each row and each column that this piece crosses. X is east and Z south, so when going north
            // the water is in the east, and when going east it is in the south.
            for (var row = Math.Max(0, First(a.Z, b.Z, minZ, cell)); row < rows && minZ + row * cell < Math.Max(a.Z, b.Z); row++)
            {
                var x = (a.X + (b.X - a.X) * (minZ + row * cell - a.Z) / (b.Z - a.Z) - minX) / cell;
                if (x < 0 || x >= columns) continue;
                var column = (int)x;
                cutRight[row * columns + column] = true;
                Seed(column, row, x - column, b.Z > a.Z);
                Seed(column + 1, row, column + 1 - x, b.Z < a.Z);
            }
            for (var column = Math.Max(0, First(a.X, b.X, minX, cell)); column < columns && minX + column * cell < Math.Max(a.X, b.X); column++)
            {
                var z = (a.Z + (b.Z - a.Z) * (minX + column * cell - a.X) / (b.X - a.X) - minZ) / cell;
                if (z < 0 || z >= rows) continue;
                var row = (int)z;
                cutDown[row * columns + column] = true;
                Seed(column, row, z - row, b.X < a.X);
                Seed(column, row + 1, row + 1 - z, b.X > a.X);
            }
        }

        var queue = new Queue<int>();
        void Spread(Func<int, int, bool> allowed, bool acrossShore)
        {
            for (var i = 0; i < sea.Length; i++)
                if (sea[i] is not null && allowed(i % columns, i / columns)) queue.Enqueue(i);
            while (queue.TryDequeue(out var i))
            {
                var (column, row) = (i % columns, i / columns);
                Visit(column + 1, row, cutRight[i]);
                Visit(column, row + 1, cutDown[i]);
                if (column > 0) Visit(column - 1, row, cutRight[i - 1]);
                if (row > 0) Visit(column, row - 1, cutDown[i - columns]);

                void Visit(int c, int r, bool cut)
                {
                    if (c >= columns || r >= rows || cut && !acrossShore || sea[r * columns + c] is not null || !allowed(c, r)) return;
                    sea[r * columns + c] = sea[i];
                    queue.Enqueue(r * columns + c);
                }
            }
        }
        Spread(isKnown, acrossShore: false);
        for (var i = 0; i < sea.Length; i++)
            if (!isKnown(i % columns, i / columns)) sea[i] = null;
        Spread((_, _) => true, acrossShore: true);
        return sea.Contains(true) ? sea.Select(s => s == true).ToArray() : null;
    }

    /// <summary>The first line of the grid that a piece from a to b crosses.</summary>
    private static int First(double a, double b, double origin, double cell) => (int)Math.Ceiling((Math.Min(a, b) - origin) / cell);
}
