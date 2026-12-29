using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Weltgleis.Core.Network;
using Weltgleis.Core.Terrain;

namespace Weltgleis.Game;

/// <summary>
/// The landscape in tiles of 200 m: a fine mesh for tiles with track (finer still where there are walls), a
/// coarser one without, and a much coarser
/// one for everything far away. Around the measured area a flat plain reaches to the horizon.
/// </summary>
public partial class TerrainView : Node3D
{
    private const double Tile = 200;
    private const float FarAway = 800, Skirt = 3;

    private sealed record TileMeshes(Vector3 Centre, ArrayMesh Near, ArrayMesh Far);

    // Building the meshes takes a moment; restarting the scene reuses them.
    private static (TerrainGrid Grid, List<TileMeshes> Tiles)? _cache;

    public TerrainView(TerrainGrid grid, TerrainShaper shaper, TrackGraph graph)
    {
        if (_cache?.Grid != grid) _cache = (grid, Build(grid, shaper, graph));
        foreach (var tile in _cache.Value.Tiles)
        {
            AddChild(new MeshInstance3D
            {
                Mesh = tile.Near,
                Position = tile.Centre,
                VisibilityRangeEnd = FarAway,
            });
            AddChild(new MeshInstance3D
            {
                Mesh = tile.Far,
                Position = tile.Centre,
                VisibilityRangeBegin = FarAway,
            });
        }
        AddPlain(grid, graph.Data.OriginHeight);
    }

    private static List<TileMeshes> Build(TerrainGrid grid, TerrainShaper shaper, TrackGraph graph)
    {
        var withTrack = new HashSet<(int, int)>();
        for (var i = 0; i < graph.Count; i++)
            foreach (var dx in new[] { -15, 15 })
                foreach (var dz in new[] { -15, 15 })
                    withTrack.Add(((int)((graph[i].X + dx - grid.MinX) / Tile), (int)((graph[i].Z + dz - grid.MinZ) / Tile)));
        var withWalls = new HashSet<(int, int)>();
        foreach (var wall in graph.Data.Walls ?? [])
            foreach (var point in wall.Points)
                foreach (var dx in new[] { -10, 10 })
                    foreach (var dz in new[] { -10, 10 })
                        withWalls.Add(((int)((point[0] + dx - grid.MinX) / Tile), (int)((point[1] + dz - grid.MinZ) / Tile)));

        var columns = (int)Math.Ceiling((grid.MaxX - grid.MinX) / Tile);
        var rows = (int)Math.Ceiling((grid.MaxZ - grid.MinZ) / Tile);
        var tiles = (from column in Enumerable.Range(0, columns) from row in Enumerable.Range(0, rows) select (column, row)).ToList();

        // The heights are plain computation and run in parallel; the meshes are made on this thread.
        var heights = new (float[] Near, int NearSteps, float[] Far, int FarSteps)[tiles.Count];
        Parallel.For(0, tiles.Count, i =>
        {
            var (column, row) = tiles[i];
            var (x, z) = (grid.MinX + column * Tile, grid.MinZ + row * Tile);
            var near = withWalls.Contains(tiles[i]) ? 160 : withTrack.Contains(tiles[i]) ? 80 : 20;
            const int far = 10;
            // One ring of extra points, so that the shading matches across tile edges.
            float[] Sample(int steps) =>
                shaper.Heights(x - Tile / steps, z - Tile / steps, Tile / steps, steps + 3, steps + 3);
            heights[i] = (Sample(near), near, Sample(far), far);
        });

        var material = new StandardMaterial3D { VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Roughness = 1 };
        return tiles.Select((tile, i) =>
        {
            var centre = new Vector3((float)(grid.MinX + (tile.column + 0.5) * Tile), 0,
                (float)(grid.MinZ + (tile.row + 0.5) * Tile));
            var h = heights[i];
            return new TileMeshes(centre, Mesh(h.Near, h.NearSteps, material), Mesh(h.Far, h.FarSteps, material));
        }).ToList();
    }

    /// <summary>A square of steps x steps cells around the origin, with a skirt that hides gaps between tiles.</summary>
    private static ArrayMesh Mesh(float[] heights, int steps, Material material)
    {
        var cell = (float)(Tile / steps);
        var side = steps + 1;
        var vertices = new List<Vector3>(side * side + 4 * side);
        var normals = new List<Vector3>(vertices.Capacity);
        var colours = new List<Color>(vertices.Capacity);
        var indices = new List<int>(6 * steps * steps + 24 * steps);
        float At(int column, int row) => heights[(row + 1) * (steps + 3) + column + 1];

        for (var row = 0; row < side; row++)
            for (var column = 0; column < side; column++)
            {
                var normal = new Vector3(At(column - 1, row) - At(column + 1, row), 2 * cell,
                    At(column, row - 1) - At(column, row + 1)).Normalized();
                vertices.Add(new Vector3(column * cell - (float)Tile / 2, At(column, row), row * cell - (float)Tile / 2));
                normals.Add(normal);
                // Steep banks show more earth than meadow.
                var steep = Mathf.Clamp((1 - normal.Y) * 8, 0, 1);
                colours.Add(new Color(0.24f, 0.36f, 0.16f).Lerp(new Color(0.34f, 0.29f, 0.19f), steep));
            }

        for (var row = 0; row < steps; row++)
            for (var column = 0; column < steps; column++)
            {
                var a = row * side + column;
                indices.AddRange([a, a + 1, a + side, a + 1, a + side + 1, a + side]);
            }

        // The four edges, each going clockwise seen from above.
        foreach (var edge in new Func<int, int>[]
                 {
                     k => k, k => k * side + steps, k => steps * side + steps - k, k => (steps - k) * side,
                 })
            for (var k = 0; k < side; k++)
            {
                var top = edge(k);
                vertices.Add(vertices[top] + Vector3.Down * Skirt);
                normals.Add(normals[top]);
                colours.Add(colours[top]);
                if (k == 0) continue;
                var (below, before) = (vertices.Count - 1, edge(k - 1));
                indices.AddRange([before, below - 1, top, top, below - 1, below]);
            }

        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Godot.Mesh.ArrayType.Max);
        arrays[(int)Godot.Mesh.ArrayType.Vertex] = vertices.ToArray();
        arrays[(int)Godot.Mesh.ArrayType.Normal] = normals.ToArray();
        arrays[(int)Godot.Mesh.ArrayType.Color] = colours.ToArray();
        arrays[(int)Godot.Mesh.ArrayType.Index] = indices.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Godot.Mesh.PrimitiveType.Triangles, arrays);
        mesh.SurfaceSetMaterial(0, material);
        return mesh;
    }

    private void AddPlain(TerrainGrid grid, double originHeight)
    {
        var edge = Enumerable.Range(0, 200).SelectMany(i =>
        {
            var x = grid.MinX + (grid.MaxX - grid.MinX) * i / 199;
            var z = grid.MinZ + (grid.MaxZ - grid.MinZ) * i / 199;
            return new[] { grid.Height(x, grid.MinZ), grid.Height(x, grid.MaxZ), grid.Height(grid.MinX, z), grid.Height(grid.MaxX, z) };
        }).Order().ToList();
        var level = (float)(edge[edge.Count / 2] - originHeight) - 0.5f;

        const float horizon = 8000;
        var (west, east) = ((float)grid.MinX, (float)(grid.MinX + Math.Ceiling((grid.MaxX - grid.MinX) / Tile) * Tile));
        var (north, south) = ((float)grid.MinZ, (float)(grid.MinZ + Math.Ceiling((grid.MaxZ - grid.MinZ) / Tile) * Tile));
        var material = Draw.Material(new Color(0.24f, 0.36f, 0.16f), 1);
        foreach (var (x0, z0, x1, z1) in new[]
                 {
                     (-horizon, -horizon, horizon, north), (-horizon, south, horizon, horizon),
                     (-horizon, north, west, south), (east, north, horizon, south),
                 })
            AddChild(new MeshInstance3D
            {
                Mesh = new PlaneMesh { Size = new Vector2(x1 - x0, z1 - z0), Material = material },
                Position = new Vector3((x0 + x1) / 2, level, (z0 + z1) / 2),
            });
    }
}
