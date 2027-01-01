using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using Weltgleis.Core.Looks;
using Weltgleis.Core.Network;
using Weltgleis.Core.Terrain;
using Weltgleis.Game.Models;

namespace Weltgleis.Game;

/// <summary>
/// The landscape along the line in tiles of 200 m: a fine mesh for tiles with track (finer still where there are
/// walls), a coarser one without, and a much coarser one for everything far away. The tiles around the start are
/// built before the drive, the others in the background while the train is already running. Beyond the tiles a very coarse
/// mesh carries the land on to the horizon.
/// </summary>
public partial class TerrainView : Node3D
{
    private const double Tile = 200;
    private const double Corridor = 900;   // m from the track that are built as tiles
    private const double AtOnce = 500;     // m around the start that are ready when the game appears
    private const double Outer = 100, Around = 3000;
    internal const float FarAway = 800;
    private const float Skirt = 12;
    private const int TilesPerFrame = 1;
    // Tiles are only kept around the camera, so that a long line needs no more memory than a short one.
    private const double Kept = 500;       // m beyond the sight after which a tile is thrown away
    private const double Look = 0.25;      // s between two looks at what is missing

    private static readonly Color Water = new(0.14f, 0.22f, 0.25f);

    private sealed record Square(int Column, int Row, int NearSteps);

    /// <summary>The content of a mesh. Made in the background; only handing it to the graphics card is not.</summary>
    /// <param name="Uvs">Metres on each face, for surfaces with a texture.</param>
    /// <param name="Sizes">Length and height of the wall that a corner belongs to, if it gets windows.</param>
    internal sealed record Shape(Vector3[] Vertices, Vector3[] Normals, Color[] Colours, int[] Indices, Vector2[]? Uvs = null, Vector2[]? Sizes = null);

    /// <summary>What the tiles are made from. It is replaced as a whole when somebody edits the landscape.</summary>
    private sealed record Model(TerrainGrid Grid, TerrainShaper Shaper, Planting Planting, GeoFrame Frame, IReadOnlyList<TreeStyle> Trees, int Version);

    private sealed record Computed(Square Square, int Version, Shape Near, Shape Far, List<Vector3> Wet, SceneryMesh.Computed Scenery, GrassField.Plot? Grass);

    private sealed record TileMeshes(Vector3 Centre, ArrayMesh Near, ArrayMesh Far, ArrayMesh? Water);

    /// <summary>What is computed before the drive, and the queue of what comes later.</summary>
    public abstract class Plan;

    private sealed class Work : Plan
    {
        private volatile Model _model = null!;
        public required Model Model { get => _model; set => _model = value; }
        public required Dictionary<(int, int), Square> Squares { get; init; }
        public required Computed[] First { get; init; }

        public required Shape Surroundings { get; init; }
        public required ConcurrentQueue<Computed> Ready { get; init; }
        public required CancellationTokenSource Stop { get; init; }
    }

    private readonly Work _work;
    private readonly Dictionary<(int, int), Node3D> _tiles = [];
    // Tiles that were edited must not be covered by older ones that are still being computed.
    private readonly Dictionary<(int, int), int> _newest = [];

    /// <summary>Edited tiles, computed and ready to be shown.</summary>
    public abstract class Revision;

    private sealed class Revised(Model model, Computed[] tiles) : Revision
    {
        public Model Model => model;
        public Computed[] Tiles => tiles;
    }

    /// <summary>Computes the tiles around some places again. Meant for the background, one at a time.</summary>
    /// <param name="places">Circles in which something has changed.</param>
    internal Revision Revise(TerrainGrid grid, TerrainShaper shaper, Planting planting, IReadOnlyCollection<(Point At, double Radius)> places)
    {
        const double beside = 45; // m, how far banks, roads and the shading reach beyond a change
        var model = _work.Model with { Grid = grid, Shaper = shaper, Planting = planting, Version = _work.Model.Version + 1 };
        var tiles = new HashSet<(int, int)>();
        foreach (var (at, radius) in places)
            for (var column = (int)Math.Floor((at.X - radius - beside - grid.MinX) / Tile); column <= (at.X + radius + beside - grid.MinX) / Tile; column++)
                for (var row = (int)Math.Floor((at.Z - radius - beside - grid.MinZ) / Tile); row <= (at.Z + radius + beside - grid.MinZ) / Tile; row++)
                    tiles.Add((column, row));
        var squares = tiles.Select(t => _work.Squares.GetValueOrDefault(t)).OfType<Square>().ToList();
        var computed = new Computed[squares.Count];
        Parallel.For(0, squares.Count, i =>
        {
            var square = squares[i];
            // Roads and brushes need a finer mesh than an empty meadow.
            computed[i] = Compute(model, square with { NearSteps = Math.Max(square.NearSteps, 40) });
        });
        return new Revised(model, computed);
    }

    internal void Show(Revision revision)
    {
        var revised = (Revised)revision;
        _work.Model = revised.Model;
        foreach (var tile in revised.Tiles)
        {
            _newest[(tile.Square.Column, tile.Square.Row)] = tile.Version;
            Show(tile);
        }
    }

    private static readonly StandardMaterial3D Plain =
        new() { VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Roughness = 1 };

    private static Material Ground => Graphics.Current.Ground ? Materials.Of("terrain") : Plain;

    private static readonly StandardMaterial3D River =
        new() { AlbedoColor = Water, Roughness = 0.08f, Metallic = 0.1f };

    private readonly LodField? _field;
    private GrassField? _grass;
    private readonly HashSet<(int, int)> _making = [];
    private readonly Dictionary<(int, int), double> _wanted = [];
    private double _sinceLook = double.MaxValue;
    private bool _running;
    private readonly Dictionary<(int, int), LodBatch> _trees = [];

    /// <param name="field">Draws the trees, unless they have the plain look.</param>
    internal TerrainView(Plan plan, LodField? field) => (_work, _field) = ((Work)plan, field);

    /// <summary>Makes the meshes around the start, step by step, and starts on the others.</summary>
    public IEnumerable<double> BuildFirst()
    {
        WaterMirror.Ground = at =>
        {
            var here = ToLocal(at);
            return (float)_work.Model.Shaper.Ground(here.X, here.Z);
        };
        if (Graphics.Current.GrassReach > 0) AddChild(_grass = new GrassField());
        AddChild(new MeshInstance3D { Mesh = Mesh(_work.Surroundings, Ground) });
        for (var i = 0; i < _work.First.Length; i++)
        {
            Show(_work.First[i]);
            yield return (i + 1.0) / _work.First.Length;
        }
        _running = true;
    }

    public void Stop() => _work.Stop.Cancel();

    public override void _ExitTree() => WaterMirror.Ground = null;

    public override void _Process(double delta)
    {
        for (var i = 0; i < TilesPerFrame && _work.Ready.TryDequeue(out var computed); i++)
        {
            _making.Remove((computed.Square.Column, computed.Square.Row));
            Show(computed);
        }
        if (!_running || _work.Stop.IsCancellationRequested || (_sinceLook += delta) < Look && _making.Count > 2) return;
        _sinceLook = 0;
        if (GetViewport().GetCamera3D() is { } camera) LookAround(ToLocal(camera.GlobalPosition));
    }

    /// <summary>Metres from the camera within which tiles are made. The camera itself sees 5000 m.</summary>
    private static double Sight => Math.Clamp(Graphics.Current.ViewDistance, 1500, 5000);

    /// <summary>Makes the nearest tiles that are missing, in the background, and throws away those that are far behind.</summary>
    private void LookAround(Vector3 eye)
    {
        var grid = _work.Model.Grid;
        double Away((int Column, int Row) t) =>
            new Vector2((float)(grid.MinX + (t.Column + 0.5) * Tile) - eye.X, (float)(grid.MinZ + (t.Row + 0.5) * Tile) - eye.Z).Length();
        foreach (var key in _tiles.Keys.Where(k => Away(k) > Sight + Kept).ToList()) Drop(key);

        var free = Math.Max(1, System.Environment.ProcessorCount - 2) * 2 - _making.Count;
        if (free <= 0 || _work.Ready.Count > 30) return;
        _wanted.Clear();
        foreach (var key in _work.Squares.Keys)
            if (!_tiles.ContainsKey(key) && !_making.Contains(key) && Away(key) is var away && away < Sight) _wanted[key] = away;
        foreach (var (key, _) in _wanted.OrderBy(w => w.Value).Take(free))
        {
            _making.Add(key);
            var (work, square) = (_work, _work.Squares[key]);
            _ = Background.Run(() =>
            {
                if (work.Stop.IsCancellationRequested) return;
                try
                {
                    work.Ready.Enqueue(Compute(work.Model, square));
                }
                catch (Exception e)
                {
                    GD.PushError($"Terrain: {e}");
                }
            });
        }
    }

    private void Drop((int, int) key)
    {
        if (_tiles.Remove(key, out var old)) old.QueueFree();
        if (_trees.Remove(key, out var felled)) _field?.Hide(felled);
        _grass?.Hide(key);
    }

    private void Show(Computed computed)
    {
        var key = (computed.Square.Column, computed.Square.Row);
        if (computed.Version < _newest.GetValueOrDefault(key)) return;
        Drop(key);
        if (computed.Grass is { } plot) _grass?.Show(key, plot);
        if (computed.Scenery.Trees is { } trees) _field?.Show(_trees[key] = trees);
        var node = _tiles[key] = new Node3D();
        AddChild(node);
        var tile = Meshes(_work.Model.Grid, computed);
        SceneryMesh.Show(node, computed.Scenery, tile.Centre);
        node.AddChild(new MeshInstance3D { Mesh = tile.Near, Position = tile.Centre, VisibilityRangeEnd = FarAway });
        node.AddChild(new MeshInstance3D { Mesh = tile.Far, Position = tile.Centre, VisibilityRangeBegin = FarAway });
        if (tile.Water is not null)
        {
            var water = new MeshInstance3D { Mesh = tile.Water, Position = tile.Centre };
            if (Graphics.MirrorsWater) WaterMirror.Prepare(water);
            node.AddChild(water);
        }
    }

    /// <summary>Computes the tiles around the start and everything far away. Meant for the background.</summary>
    public static Plan Prepare(TerrainGrid grid, TerrainShaper shaper, Planting planting, TrackGraph graph, LookStyle look, Vector3 start)
    {
        HashSet<(int, int)> TilesWithin(IEnumerable<(double X, double Z)> places, double reach)
        {
            var found = new HashSet<(int, int)>();
            foreach (var (x, z) in places)
                for (var column = (int)Math.Floor((x - reach - grid.MinX) / Tile); column <= (x + reach - grid.MinX) / Tile; column++)
                    for (var row = (int)Math.Floor((z - reach - grid.MinZ) / Tile); row <= (z + reach - grid.MinZ) / Tile; row++)
                        found.Add((column, row));
            return found;
        }

        var track = Enumerable.Range(0, graph.Count).Select(i => (graph[i].X, graph[i].Z)).ToList();
        var withTrack = TilesWithin(track, 15);
        var withWalls = TilesWithin((graph.Data.Walls ?? []).SelectMany(w => w.Points).Select(p => (p[0], p[1])), 10);
        var columns = (int)Math.Ceiling((grid.MaxX - grid.MinX) / Tile);
        var rows = (int)Math.Ceiling((grid.MaxZ - grid.MinZ) / Tile);
        // Every tenth point of the track is plenty to find the corridor.
        var tiles = TilesWithin(track.Where((_, i) => i % 10 == 0), Corridor)
            .Where(t => t.Item1 >= 0 && t.Item2 >= 0 && t.Item1 < columns && t.Item2 < rows)
            .ToHashSet();

        double Distance((int Column, int Row) t) => new Vector2((float)(grid.MinX + (t.Column + 0.5) * Tile) - start.X,
            (float)(grid.MinZ + (t.Row + 0.5) * Tile) - start.Z).Length();
        var plans = tiles.OrderBy(Distance)
            .Select(t => new Square(t.Item1, t.Item2, withWalls.Contains(t) ? 160 : withTrack.Contains(t) ? 80
                : planting.Roads(grid.MinX + t.Item1 * Tile, grid.MinZ + t.Item2 * Tile, Tile).Any() ? 40 : 20))
            .ToList();
        var first = plans.TakeWhile(p => Distance((p.Column, p.Row)) <= AtOnce).ToList();

        var model = new Model(grid, shaper, planting, GeoFrame.Of(graph.Data), look.Trees, 0);
        var computed = new Computed[first.Count];
        Parallel.For(0, first.Count, i => computed[i] = Compute(model, first[i]));

        return new Work
        {
            Model = model,
            Squares = plans.ToDictionary(p => (p.Column, p.Row)),
            First = computed,
            Surroundings = Surroundings(grid, shaper, planting, tiles),
            Ready = new ConcurrentQueue<Computed>(),
            Stop = new CancellationTokenSource(),
        };
    }

    private static Computed Compute(Model model, Square plan)
    {
        var (grid, shaper, planting) = (model.Grid, model.Shaper, model.Planting);
        var (x, z) = (grid.MinX + plan.Column * Tile, grid.MinZ + plan.Row * Tile);
        // One ring of extra points, so that the shading matches across tile edges.
        float[] Sample(int steps) =>
            shaper.Heights(x - Tile / steps, z - Tile / steps, Tile / steps, steps + 3, steps + 3);

        // Water as flat squares of 10 m, reaching one square into the land: the shore is where the ground rises
        // out of the water. One ring of squares around the tile is looked at too.
        var wet = new List<Vector3>();
        const double square = 10;
        const int count = (int)(Tile / square);
        if (grid.HasWater)
        {
            var levels = new double?[count + 2, count + 2];
            for (var row = 0; row < count + 2; row++)
                for (var column = 0; column < count + 2; column++)
                    levels[column, row] = shaper.WaterLevel(x + (column - 0.5) * square, z + (row - 0.5) * square);
            for (var row = 0; row < count; row++)
                for (var column = 0; column < count; column++)
                {
                    double? level = null;
                    for (var i = column; i <= column + 2; i++)
                        for (var j = row; j <= row + 2; j++)
                            if (levels[i, j] is { } there && !(level <= there)) level = there;
                    if (level is { } height)
                        wet.Add(new Vector3((float)(column * square - Tile / 2), (float)height - 0.2f,
                            (float)(row * square - Tile / 2)));
                }
        }
        Func<Vector3, Vector3, Vector3, bool>? inTunnel = null;
        if (shaper.TunnelNear(x, z, Tile))
        {
            var (cx, cz) = (x + Tile / 2, z + Tile / 2);
            inTunnel = (a, b, c) => shaper.BlocksTunnel((cx + a.X, cz + a.Z, a.Y), (cx + b.X, cz + b.Z, b.Y),
                (cx + c.X, cz + c.Z, c.Y));
        }
        Func<Vector3, Vector3, Color> Colour(bool far) =>
            (at, normal) => SceneryMesh.GroundColour(planting, x + Tile / 2 + at.X, z + Tile / 2 + at.Z, normal, far);
        var near = Sample(plan.NearSteps);
        if (Graphics.Current.HasWildGround)
        {
            var (cell, across) = (Tile / plan.NearSteps, plan.NearSteps + 3);
            for (var i = 0; i < near.Length; i++) near[i] += (float)planting.Hump(x + (i % across - 1) * cell, z + (i / across - 1) * cell);
        }
        planting.LevelRoads(near, x - Tile / plan.NearSteps, z - Tile / plan.NearSteps, Tile / plan.NearSteps, plan.NearSteps + 3, plan.NearSteps + 3, shaper.Height);
        // On the triangles of the fine mesh, so that everything stands on the ground as it is drawn. The ring of extra
        // points serves roads that reach a little into the next tile.
        double Height(double px, double pz)
        {
            var (fx, fz) = (Math.Clamp((px - x) / Tile * plan.NearSteps, -1, plan.NearSteps + 1), Math.Clamp((pz - z) / Tile * plan.NearSteps, -1, plan.NearSteps + 1));
            var (i, j) = (Math.Min((int)Math.Floor(fx), plan.NearSteps), Math.Min((int)Math.Floor(fz), plan.NearSteps));
            var (tx, tz) = (fx - i, fz - j);
            double At(int column, int row) => near[(row + 1) * (plan.NearSteps + 3) + column + 1];
            return tx + tz <= 1 ? At(i, j) + (At(i + 1, j) - At(i, j)) * tx + (At(i, j + 1) - At(i, j)) * tz
                : At(i + 1, j + 1) + (At(i, j + 1) - At(i + 1, j + 1)) * (1 - tx) + (At(i + 1, j) - At(i + 1, j + 1)) * (1 - tz);
        }
        return new Computed(plan, model.Version, Patch(near, plan.NearSteps, inTunnel, Colour(far: false)), Patch(Sample(10), 10, null, Colour(far: true)), wet,
            SceneryMesh.Compute(planting, x, z, Tile, Height, grid.IsWater, model.Frame, model.Trees),
            Graphics.Current.GrassReach > 0 ? new(x, z, Tile, Height, planting, grid.IsWater) : null);
    }

    private static TileMeshes Meshes(TerrainGrid grid, Computed c)
    {
        var centre = new Vector3((float)(grid.MinX + (c.Square.Column + 0.5) * Tile), 0,
            (float)(grid.MinZ + (c.Square.Row + 0.5) * Tile));
        ArrayMesh? water = null;
        if (c.Wet.Count > 0)
        {
            var surface = new SurfaceTool();
            surface.Begin(Godot.Mesh.PrimitiveType.Triangles);
            surface.SetMaterial(River);
            surface.SetNormal(Vector3.Up);
            foreach (var corner in c.Wet)
            {
                var (a, b, d, e) = (corner, corner + new Vector3(10, 0, 0), corner + new Vector3(10, 0, 10), corner + new Vector3(0, 0, 10));
                foreach (var vertex in new[] { a, b, d, a, d, e }) surface.AddVertex(vertex);
            }
            water = surface.Commit();
        }
        return new TileMeshes(centre, Mesh(c.Near, Ground), Mesh(c.Far, Ground), water);
    }

    /// <summary>
    /// A square of steps x steps cells around the origin, with a skirt that hides gaps between tiles. Triangles
    /// that would stand inside a tunnel are left out.
    /// </summary>
    private static Shape Patch(float[] heights, int steps, Func<Vector3, Vector3, Vector3, bool>? inTunnel,
        Func<Vector3, Vector3, Color> ground)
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
                colours.Add(ground(vertices[^1], normal));
            }

        void Triangle(int a, int b, int c)
        {
            if (inTunnel is null || !inTunnel(vertices[a], vertices[b], vertices[c])) indices.AddRange([a, b, c]);
        }
        for (var row = 0; row < steps; row++)
            for (var column = 0; column < steps; column++)
            {
                var a = row * side + column;
                Triangle(a, a + 1, a + side);
                Triangle(a + 1, a + side + 1, a + side);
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
                Triangle(before, below - 1, top);
                Triangle(top, below - 1, below);
            }

        return new Shape([.. vertices], [.. normals], [.. colours], [.. indices]);
    }

    internal static ArrayMesh Mesh(Shape shape, Material material)
    {
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Godot.Mesh.ArrayType.Max);
        arrays[(int)Godot.Mesh.ArrayType.Vertex] = shape.Vertices;
        arrays[(int)Godot.Mesh.ArrayType.Normal] = shape.Normals;
        arrays[(int)Godot.Mesh.ArrayType.Color] = shape.Colours;
        if (shape.Uvs is not null) arrays[(int)Godot.Mesh.ArrayType.TexUV] = shape.Uvs;
        if (shape.Sizes is not null) arrays[(int)Godot.Mesh.ArrayType.TexUV2] = shape.Sizes;
        arrays[(int)Godot.Mesh.ArrayType.Index] = shape.Indices;
        var mesh = new ArrayMesh();
        mesh.AddTriangles(arrays);
        mesh.SurfaceSetMaterial(0, material);
        return mesh;
    }

    /// <summary>Everything around the tiles, in cells of 100 m. Beyond the measured area the edge continues.</summary>
    private static Shape Surroundings(TerrainGrid grid, TerrainShaper shaper, Planting planting, HashSet<(int, int)> tiles)
    {
        var minX = grid.MinX - Around;
        var minZ = grid.MinZ - Around;
        var columns = (int)Math.Ceiling((grid.MaxX - grid.MinX + 2 * Around) / Outer) + 1;
        var rows = (int)Math.Ceiling((grid.MaxZ - grid.MinZ + 2 * Around) / Outer) + 1;
        var vertices = new List<Vector3>(columns * rows);
        var normals = new List<Vector3>(columns * rows);
        var colours = new List<Color>(columns * rows);
        var indices = new List<int>();
        for (var row = 0; row < rows; row++)
            for (var column = 0; column < columns; column++)
            {
                var (x, z) = (minX + column * Outer, minZ + row * Outer);
                var height = (float)shaper.Ground(x, z);
                var normal = new Vector3((float)(shaper.Ground(x - Outer, z) - shaper.Ground(x + Outer, z)), (float)(2 * Outer),
                    (float)(shaper.Ground(x, z - Outer) - shaper.Ground(x, z + Outer))).Normalized();
                vertices.Add(new Vector3((float)x, height - 0.5f, (float)z));
                normals.Add(normal);
                colours.Add(grid.IsWater(x, z) ? Water : SceneryMesh.GroundColour(planting, x, z, normal, far: true));
            }

        for (var row = 0; row + 1 < rows; row++)
            for (var column = 0; column + 1 < columns; column++)
            {
                var (x, z) = (minX + (column + 0.5) * Outer, minZ + (row + 0.5) * Outer);
                if (tiles.Contains(((int)Math.Floor((x - grid.MinX) / Tile), (int)Math.Floor((z - grid.MinZ) / Tile)))) continue;
                var a = row * columns + column;
                indices.AddRange([a, a + 1, a + columns, a + 1, a + columns + 1, a + columns]);
            }
        return new Shape([.. vertices], [.. normals], [.. colours], [.. indices]);
    }
}
