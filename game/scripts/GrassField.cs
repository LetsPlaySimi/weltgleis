using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Weltgleis.Core.Terrain;
using Weltgleis.Game.Models;

namespace Weltgleis.Game;

/// <summary>
/// Blades of grass around the camera. The world is far too large to keep them all, so they are made in squares when the camera comes near,
/// in the background, and thrown away behind it. The same place always gets the same grass. Shown by grass.gdshader.
/// </summary>
internal sealed partial class GrassField : Node3D
{
    private const double Square = 25, Ahead = 1.6;  // m, and how much further than it is seen grass is made
    private const ulong Every = 200;                // ms between two looks around, also while the time of the game stands still
    private const int Numbers = 20;                 // for each tuft: a transform of 3 x 4, a colour that nobody uses, and the custom data
    private const double Spacing = 0.4;             // m between two places for a tuft
    private const int Making = 8, Blades = 13;

    /// <summary>What has to be known of a tile of the landscape.</summary>
    /// <param name="Height">Of the ground as it is drawn.</param>
    public sealed record Plot(double MinX, double MinZ, double Size, Func<double, double, double> Height, Planting Planting, Func<double, double, bool> IsWater);

    private sealed record Made((int, int) Key, Plot From, Vector3 Centre, int Count, float[] Buffer);

    private readonly Dictionary<(int, int), Plot> _plots = [];
    private readonly Dictionary<(int, int), (Plot From, MultiMeshInstance3D? Node)> _squares = [];
    private readonly HashSet<(int, int)> _making = [];
    private readonly ConcurrentQueue<Made> _made = new();
    private readonly double _reach = Graphics.Current.GrassReach;
    private readonly ShaderMaterial _material = Materials.Of("grass");
    private ArrayMesh? _tuft;
    private double _size;
    private ulong _next;

    public override void _Ready()
    {
        _material.SetShaderParameter("reach", _reach);
        (_tuft = Tuft()).SurfaceSetMaterial(0, _material);
    }

    /// <summary>A tile is there, or there again after a change.</summary>
    public void Show((int, int) tile, Plot plot) => (_plots[tile], _size) = (plot, plot.Size);

    public override void _Process(double delta)
    {
        for (var i = 0; i < 2 && _made.TryDequeue(out var made); i++) Add(made);
        if (Time.GetTicksMsec() < _next || GetViewport().GetCamera3D() is not { } eye || _plots.Count == 0) return;
        _next = Time.GetTicksMsec() + Every;
        var at = ToLocal(eye.GlobalPosition);
        var (column, row, around) = ((int)Math.Floor(at.X / Square), (int)Math.Floor(at.Z / Square), (int)Math.Ceiling(_reach * Ahead / Square));
        double Away((int C, int R) key) => Math.Sqrt(Math.Pow((key.C + 0.5) * Square - at.X, 2) + Math.Pow((key.R + 0.5) * Square - at.Z, 2));

        foreach (var (key, (from, node)) in _squares.ToList())
        {
            if (Away(key) < (around + 2) * Square && from == PlotAt(key)) continue;
            node?.QueueFree();
            _squares.Remove(key);
        }
        var wanted = Enumerable.Range(-around, 2 * around + 1).SelectMany(c => Enumerable.Range(-around, 2 * around + 1).Select(r => (column + c, row + r)))
            .Where(k => !_squares.ContainsKey(k) && !_making.Contains(k)).OrderBy(Away);
        foreach (var key in wanted)
        {
            if (_making.Count >= Making) break;
            if (PlotAt(key) is not { } plot) continue;
            _making.Add(key);
            _ = Background.Run(() => _made.Enqueue(Make(key, plot)));
        }
    }

    private Plot? PlotAt((int C, int R) key)
    {
        // The tiles do not begin at a multiple of a square, so the one below its middle counts.
        var (x, z) = ((key.C + 0.5) * Square, (key.R + 0.5) * Square);
        var any = _plots.First();
        var (column, row) = (any.Key.Item1 + (int)Math.Floor((x - any.Value.MinX) / _size), any.Key.Item2 + (int)Math.Floor((z - any.Value.MinZ) / _size));
        return _plots.GetValueOrDefault((column, row));
    }

    private void Add(Made made)
    {
        _making.Remove(made.Key);
        MultiMeshInstance3D? node = null;
        if (made.Count > 0)
            AddChild(node = new MultiMeshInstance3D
            {
                Multimesh = new MultiMesh
                {
                    TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                    UseColors = true,
                    UseCustomData = true,
                    Mesh = _tuft,
                    InstanceCount = made.Count,
                    Buffer = made.Buffer,
                },
                Position = made.Centre,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                VisibilityRangeEnd = (float)(_reach + Square),
            });
        _squares[made.Key] = (made.From, node);
    }

    /// <summary>How thick the grass stands, from 0 to 1, and how high it is in metres.</summary>
    private static (double Density, double Height) Of(LandCover cover) => cover switch
    {
        LandCover.Field => (1, 0.42),
        LandCover.Sand or LandCover.Rock => (0.03, 0.2),
        LandCover.Works => (0.3, 0.2),
        LandCover.Town => (0.75, 0.15),
        LandCover.Park or LandCover.Gardens => (0.95, 0.1),
        LandCover.BroadleafForest or LandCover.MixedForest or LandCover.ConiferForest => (0.35, 0.24),
        LandCover.Heath or LandCover.Scrub or LandCover.Wetland => (0.9, 0.36),
        _ => (0.95, 0.2),
    };

    private static Made Make((int C, int R) key, Plot plot)
    {
        var (x0, z0) = (key.C * Square, key.R * Square);
        var centre = new Vector3((float)(x0 + Square / 2), (float)plot.Height(x0 + Square / 2, z0 + Square / 2), (float)(z0 + Square / 2));
        var steps = (int)(Square / Spacing);
        var buffer = new List<float>(steps * steps * Numbers / 2);
        for (var i = 0; i < steps; i++)
            for (var j = 0; j < steps; j++)
            {
                double Random(int purpose) => Planting.Random(key.C * steps + i, key.R * steps + j, 100 + purpose);
                var (x, z) = (x0 + (i + Random(0)) * Spacing, z0 + (j + Random(1)) * Spacing);
                // Grass grows in patches: where it stands thick it is also higher.
                var patch = 0.5 + 0.25 * (Math.Sin(x * 0.31 + Math.Sin(z * 0.17) * 2) + Math.Sin(z * 0.27 + Math.Sin(x * 0.13) * 2));
                var (density, height) = Of(plot.Planting.CoverAt(x, z));
                if (Random(2) > density * (0.45 + 0.75 * patch) || !plot.Planting.HasGrass(x, z) || plot.IsWater(x, z)) continue;
                var y = plot.Height(x, z);
                var slope = new Vector3((float)(plot.Height(x - 0.5, z) - plot.Height(x + 0.5, z)), 1, (float)(plot.Height(x, z - 0.5) - plot.Height(x, z + 0.5))).Normalized();
                var (sin, cos) = Math.SinCos(Random(3) * Math.Tau);
                // Here and there a stalk or a weed stands out.
                var tall = height * (0.5 + 0.6 * patch + 0.5 * Random(4)) * (Random(7) > 0.965 ? 2.2 : 1);
                var wide = 0.75 + 0.5 * Random(5);
                var ground = SceneryMesh.GroundColour(plot.Planting, x, z, slope, far: false);
                ReadOnlySpan<double> numbers =
                [
                    cos * wide, 0, sin * wide, x - centre.X,
                    0, tall, 0, y - centre.Y - 0.02,
                    -sin * wide, 0, cos * wide, z - centre.Z,
                    1, 1, 1, 1,
                    ground.R, ground.G, ground.B, Random(6),
                ];
                foreach (var number in numbers) buffer.Add((float)number);
            }
        return new(key, plot, centre, buffer.Count / Numbers, [.. buffer]);
    }

    /// <summary>One tuft, one metre high. Red of the corners is how far up they are.</summary>
    private static ArrayMesh Tuft()
    {
        var (vertices, normals, colours, indices) = (new List<Vector3>(), new List<Vector3>(), new List<Color>(), new List<int>());
        var random = new Random(7);
        float Next(float low, float high) => low + (high - low) * random.NextSingle();
        for (var i = 0; i < Blades; i++)
        {
            var (turn, lean) = (Mathf.Tau * (i + Next(0, 0.8f)) / Blades, Next(0.1f, 0.5f));
            var (outwards, across) = (new Vector3(Mathf.Cos(turn), 0, Mathf.Sin(turn)), new Vector3(-Mathf.Sin(turn), 0, Mathf.Cos(turn)));
            var (root, high, half) = (outwards * 0.3f * Mathf.Sqrt(Next(0, 1)), Next(0.45f, 1), Next(0.006f, 0.012f));
            var first = vertices.Count;
            foreach (var (up, width) in new[] { (0f, 1f), (0.5f, 0.8f), (1f, 0f) })
                foreach (var side in width > 0 ? new[] { -1, 1 } : [0])
                {
                    vertices.Add(root + outwards * lean * up * up + Vector3.Up * high * up + across * half * width * side);
                    normals.Add((outwards * 0.5f + Vector3.Up + across * side * 0.5f).Normalized());
                    colours.Add(new Color(up * high, 0, 0));
                }
            indices.AddRange([first, first + 2, first + 1, first + 1, first + 2, first + 3, first + 2, first + 4, first + 3]);
        }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        (arrays[(int)Mesh.ArrayType.Vertex], arrays[(int)Mesh.ArrayType.Normal]) = (vertices.ToArray(), normals.ToArray());
        (arrays[(int)Mesh.ArrayType.Color], arrays[(int)Mesh.ArrayType.Index]) = (colours.ToArray(), indices.ToArray());
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }
}
