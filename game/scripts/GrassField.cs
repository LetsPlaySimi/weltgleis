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
/// in the background, and thrown away behind it. The same place always gets the same grass, and between it weeds with leaves and flowers.
/// Shown by grass.gdshader.
/// </summary>
internal sealed partial class GrassField : Node3D
{
    private const double Square = 25, Ahead = 1.3;  // m, and how much further than it is seen grass is made
    private const ulong Every = 200;                // ms between two looks around, also while the time of the game stands still
    private const int Numbers = 20;                 // for each tuft: a transform of 3 x 4, a colour that nobody uses, and the custom data
    private const double Spacing = 0.36, WeedSpacing = 1.6; // m between two places for a tuft, and for a weed
    private const double Close = 15;                // m up to which the blades are bent
    private const double Hurry = 12;                // m that the camera may move between two looks
    private const int Making = 8, Blades = 22;

    /// <summary>What has to be known of a tile of the landscape.</summary>
    /// <param name="Height">Of the ground as it is drawn.</param>
    public sealed record Plot(double MinX, double MinZ, double Size, Func<double, double, double> Height, Planting Planting, Func<double, double, bool> IsWater);

    private sealed record Made((int, int) Key, Plot From, Vector3 Centre, Plants Grass, Plants Weeds);

    /// <summary>Things of one kind in a square. Those that are seen from furthest away come first.</summary>
    /// <param name="Own">The number of each that says how far it is seen, falling.</param>
    private sealed record Plants(float[] Buffer, float[] Own);

    private sealed record Patch(MultiMeshInstance3D Node, float[] Own, bool IsGrass);

    private sealed record Ground(Plot From, Vector3 Centre, Patch[] Patches);

    private readonly Dictionary<(int, int), Plot> _plots = [];
    private readonly Dictionary<(int, int), Ground> _squares = [];
    private readonly HashSet<(int, int)> _making = [];
    private readonly ConcurrentQueue<Made> _made = new();
    private readonly double _reach = Graphics.Current.GrassReach;
    private readonly ShaderMaterial _material = Materials.Of("grass");
    private ArrayMesh? _tuft, _farTuft, _weed;
    private double _size;
    private ulong _next;

    public override void _Ready()
    {
        _material.SetShaderParameter("reach", _reach);
        (_tuft, _farTuft, _weed) = (Tuft(simple: false), Tuft(simple: true), Weed());
        foreach (var mesh in new[] { _tuft, _farTuft, _weed }) mesh.SurfaceSetMaterial(0, _material);
    }

    /// <summary>A tile is there, or there again after a change.</summary>
    public void Show((int, int) tile, Plot plot) => (_plots[tile], _size) = (plot, plot.Size);

    /// <summary>A tile has gone.</summary>
    public void Hide((int, int) tile) => _plots.Remove(tile);

    public override void _Process(double delta)
    {
        for (var i = 0; i < 2 && _made.TryDequeue(out var made); i++) Add(made);
        if (Time.GetTicksMsec() < _next || GetViewport().GetCamera3D() is not { } eye || _plots.Count == 0) return;
        _next = Time.GetTicksMsec() + Every;
        var at = ToLocal(eye.GlobalPosition);
        var (column, row, around) = ((int)Math.Floor(at.X / Square), (int)Math.Floor(at.Z / Square), (int)Math.Ceiling(_reach * Ahead / Square));
        double Away((int C, int R) key) => Math.Sqrt(Math.Pow((key.C + 0.5) * Square - at.X, 2) + Math.Pow((key.R + 0.5) * Square - at.Z, 2));

        foreach (var (key, square) in _squares.ToList())
        {
            if (Away(key) < (around + 2) * Square && square.From == PlotAt(key))
            {
                Thin(square, at);
                continue;
            }
            foreach (var patch in square.Patches) patch.Node.QueueFree();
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
        Patch? Show(Plants plants, bool grass)
        {
            if (plants.Own.Length == 0) return null;
            var node = new MultiMeshInstance3D
            {
                Multimesh = new MultiMesh
                {
                    TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                    UseColors = true,
                    UseCustomData = true,
                    Mesh = grass ? _farTuft : _weed,
                    InstanceCount = plants.Own.Length,
                    Buffer = plants.Buffer,
                },
                Position = made.Centre,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                VisibilityRangeEnd = (float)(_reach + Square),
            };
            AddChild(node);
            return new(node, plants.Own, grass);
        }
        var square = new Ground(made.From, made.Centre, [.. new[] { Show(made.Grass, true), Show(made.Weeds, false) }.OfType<Patch>()]);
        _squares[made.Key] = square;
        if (GetViewport().GetCamera3D() is { } eye) Thin(square, ToLocal(eye.GlobalPosition));
    }

    /// <summary>Leaves out what the shader would let sink into the ground anyway at this distance, and the bends that nobody sees.</summary>
    private void Thin(Ground square, Vector3 eye)
    {
        var (x, z) = (Math.Max(0, Math.Abs(eye.X - square.Centre.X) - Square / 2), Math.Max(0, Math.Abs(eye.Z - square.Centre.Z) - Square / 2));
        var away = Math.Max(0, Math.Sqrt(x * x + z * z) - Hurry);
        // The same share as in grass.gdshader.
        var least = (float)Math.Sqrt(Math.Max(0, (away / _reach - 0.15) / 0.85));
        foreach (var patch in square.Patches)
        {
            var (low, high) = (0, patch.Own.Length);
            while (low < high)
            {
                var middle = (low + high) / 2;
                if (patch.Own[middle] >= least) low = middle + 1; else high = middle;
            }
            patch.Node.Visible = low > 0;
            patch.Node.Multimesh.VisibleInstanceCount = low;
            if (patch.IsGrass) patch.Node.Multimesh.Mesh = away < Close ? _tuft : _farTuft;
        }
    }

    /// <summary>How thick the grass stands, from 0 to 1, and how high it is in metres.</summary>
    private static (double Density, double Height) Of(LandCover cover) => cover switch
    {
        LandCover.Field => (1, 0.42),
        LandCover.Sand or LandCover.Rock => (0.03, 0.2),
        LandCover.Works => (0.7, 0.24),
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
        Plants Plant(double spacing, int purpose, Func<double, double, Func<int, double>, (double Chance, double Wide, double Tall)> of)
        {
            var steps = (int)(Square / spacing);
            var found = new List<(float Own, float[] Numbers)>(steps * steps / 2);
            for (var i = 0; i < steps; i++)
                for (var j = 0; j < steps; j++)
                {
                    double Random(int number) => Planting.Random(key.C * steps + i, key.R * steps + j, purpose + number);
                    var (x, z) = (x0 + (i + Random(0)) * Square / steps, z0 + (j + Random(1)) * Square / steps);
                    var (chance, wide, tall) = of(x, z, Random);
                    if (Random(2) > chance || !plot.Planting.HasGrass(x, z) || plot.IsWater(x, z)) continue;
                    var y = plot.Height(x, z);
                    var slope = new Vector3((float)(plot.Height(x - 0.5, z) - plot.Height(x + 0.5, z)), 1, (float)(plot.Height(x, z - 0.5) - plot.Height(x, z + 0.5))).Normalized();
                    var (sin, cos) = Math.SinCos(Random(3) * Math.Tau);
                    var ground = SceneryMesh.GroundColour(plot.Planting, x, z, slope, far: false);
                    var own = (float)Random(6);
                    found.Add((own,
                    [
                        (float)(cos * wide), 0, (float)(sin * wide), (float)(x - centre.X),
                        0, (float)tall, 0, (float)(y - centre.Y - 0.02),
                        (float)(-sin * wide), 0, (float)(cos * wide), (float)(z - centre.Z),
                        1, 1, 1, 1,
                        ground.R, ground.G, ground.B, own,
                    ]));
                }
            found.Sort((a, b) => b.Own.CompareTo(a.Own));
            return new([.. found.SelectMany(f => f.Numbers)], [.. found.Select(f => f.Own)]);
        }

        // Grass grows in patches: where it stands thick it is also higher.
        static double Thick(double x, double z) => 0.5 + 0.25 * (Math.Sin(x * 0.31 + Math.Sin(z * 0.17) * 2) + Math.Sin(z * 0.27 + Math.Sin(x * 0.13) * 2));
        var grass = Plant(Spacing, 100, (x, z, random) =>
        {
            var (patch, (density, height)) = (Thick(x, z), Of(plot.Planting.CoverAt(x, z)));
            // Here and there a stalk stands out.
            return (density * (0.6 + 0.7 * patch), 0.8 + 0.5 * random(5), height * (0.5 + 0.6 * patch + 0.5 * random(4)) * (random(7) > 0.965 ? 2 : 1));
        });
        var weeds = Plant(WeedSpacing, 120, (x, z, random) =>
        {
            var cover = plot.Planting.CoverAt(x, z);
            if (cover is LandCover.Field or LandCover.Park or LandCover.Gardens or LandCover.Sand or LandCover.Rock) return (0, 1, 1);
            // They stand in groups.
            var group = Math.Sin(x * 0.11 + 2 * Math.Sin(z * 0.07)) * Math.Sin(z * 0.13 + 2 * Math.Sin(x * 0.05));
            var size = 0.55 + 0.6 * random(4);
            return (Math.Clamp(0.12 + 0.9 * group, 0.03, 0.8), size * 0.9, size);
        });
        return new(key, plot, centre, grass, weeds);
    }

    /// <summary>One tuft, one metre high. Red of the corners is how far up they are.</summary>
    /// <param name="simple">Half as many blades, which are broader, each a single triangle.</param>
    private static ArrayMesh Tuft(bool simple)
    {
        var (vertices, normals, colours, indices) = (new List<Vector3>(), new List<Vector3>(), new List<Color>(), new List<int>());
        var random = new Random(7);
        float Next(float low, float high) => low + (high - low) * random.NextSingle();
        for (var i = 0; i < Blades; i++)
        {
            if (simple && i % 2 == 1) { for (var k = 0; k < 5; k++) Next(0, 1); continue; }
            var (turn, lean) = (Mathf.Tau * (i + Next(0, 0.8f)) / Blades, Next(0.1f, 0.5f));
            var (outwards, across) = (new Vector3(Mathf.Cos(turn), 0, Mathf.Sin(turn)), new Vector3(-Mathf.Sin(turn), 0, Mathf.Cos(turn)));
            var (root, high, half) = (outwards * 0.3f * Mathf.Sqrt(Next(0, 1)), Next(0.45f, 1), Next(0.006f, 0.012f));
            var first = vertices.Count;
            foreach (var (up, width) in simple ? [(0f, 2.2f), (1f, 0f)] : new[] { (0f, 1f), (0.5f, 0.8f), (1f, 0f) })
                foreach (var side in width > 0 ? new[] { -1, 1 } : [0])
                {
                    vertices.Add(root + outwards * lean * up * up + Vector3.Up * high * up + across * half * width * side);
                    normals.Add((outwards * 0.5f + Vector3.Up + across * side * 0.5f).Normalized());
                    colours.Add(new Color(up * high, 0, 0));
                }
            if (simple) indices.AddRange([first, first + 2, first + 1]);
            else indices.AddRange([first, first + 2, first + 1, first + 1, first + 2, first + 3, first + 2, first + 4, first + 3]);
        }
        return ToMesh(vertices, normals, colours, indices);
    }

    /// <summary>A weed, one metre high: stalks with leaves and flowers. Green of the corners is 0 for grass, 0.5 for a leaf and 1 for a flower.</summary>
    private static ArrayMesh Weed()
    {
        var (vertices, normals, colours, indices) = (new List<Vector3>(), new List<Vector3>(), new List<Color>(), new List<int>());
        var random = new Random(23);
        float Next(float low, float high) => low + (high - low) * random.NextSingle();
        void Leaf(Vector3 root, Vector3 along, Vector3 side, float kind)
        {
            // Folded along the middle and hanging at the end.
            var first = vertices.Count;
            var up = side.Cross(along).Normalized();
            if (up.Y < 0) up = -up;
            foreach (var corner in new[] { root, root + along * 0.45f + side - up * side.Length() * 0.3f, root + along * 0.45f - side - up * side.Length() * 0.3f, root + along + Vector3.Down * along.Length() * 0.25f })
            {
                vertices.Add(corner);
                normals.Add((up + Vector3.Up * 0.6f).Normalized());
                colours.Add(new Color(Mathf.Clamp(corner.Y, 0, 1), kind, 0));
            }
            indices.AddRange([first, first + 1, first + 3, first, first + 3, first + 2]);
        }
        for (var i = 0; i < 5; i++)
        {
            var turn = Mathf.Tau * (i + Next(0, 0.8f)) / 5;
            var outwards = new Vector3(Mathf.Cos(turn), 0, Mathf.Sin(turn));
            var (foot, top) = (outwards * Next(0.03f, 0.2f), outwards * Next(0.12f, 0.45f) + Vector3.Up * Next(0.6f, 1));
            Leaf(foot, top - foot, new Vector3(-outwards.Z, 0, outwards.X) * 0.006f, 0.5f);
            var spin = Next(0, 6.3f);
            for (var k = 0; k < 9; k++)
            {
                var up = (k + 0.5f) / 9;
                spin += 2.4f;
                var along = new Vector3(Mathf.Cos(spin), Next(0.1f, 0.5f), Mathf.Sin(spin)) * Mathf.Lerp(0.24f, 0.09f, up) * Next(0.8f, 1.2f);
                Leaf(foot.Lerp(top, up), along, along.Cross(Vector3.Up).Normalized() * along.Length() * 0.24f, 0.5f);
            }
            if (i % 2 == 1) continue;
            for (var k = 0; k < 7; k++)
            {
                spin += 2.4f;
                var along = new Vector3(Mathf.Cos(spin), 0.15f, Mathf.Sin(spin)) * 0.035f;
                Leaf(top + along * (0.4f + 0.28f * k) + Vector3.Down * 0.004f * k, along, new Vector3(-along.Z, 0, along.X) * 0.6f, 1);
            }
        }
        return ToMesh(vertices, normals, colours, indices);
    }

    private static ArrayMesh ToMesh(List<Vector3> vertices, List<Vector3> normals, List<Color> colours, List<int> indices)
    {
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        (arrays[(int)Mesh.ArrayType.Vertex], arrays[(int)Mesh.ArrayType.Normal]) = (vertices.ToArray(), normals.ToArray());
        (arrays[(int)Mesh.ArrayType.Color], arrays[(int)Mesh.ArrayType.Index]) = (colours.ToArray(), indices.ToArray());
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }
}
