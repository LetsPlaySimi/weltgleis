using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Godot;
using Weltgleis.Core.Looks;

namespace Weltgleis.Game.Models;

/// <summary>One level of detail of a model.</summary>
/// <param name="Far">Metres up to which it is seen.</param>
/// <param name="ShadowMesh">A simpler mesh that throws the shadow instead.</param>
/// <param name="OnlyShadow">Whether it is there for the shadow alone, because something else is seen in its place.</param>
/// <param name="Still">Whether all things of a batch are handed over once and for all, which suits the simplest level.</param>
internal sealed record LodLevel(Mesh Mesh, float Near, float Far, bool Shadow, bool Still = false, Mesh? ShadowMesh = null, bool OnlyShadow = false);

/// <summary>A model in several levels of detail, from the finest to the simplest.</summary>
internal sealed class LodModel(params LodLevel[] levels)
{
    public IReadOnlyList<LodLevel> Levels => levels;

    /// <param name="shape">Makes the shape for a level.</param>
    /// <param name="shadows">How many of the levels throw a shadow.</param>
    /// <param name="far">Metres up to which each level is seen.</param>
    public static LodModel Of(string shader, Func<int, ModelBuilder.Shape> shape, int shadows, params float[] far) => Of(shader, shape, shadows, false, far);

    /// <param name="still">Whether the last level stays as it is while the camera moves.</param>
    public static LodModel Of(string shader, Func<int, ModelBuilder.Shape> shape, int shadows, bool still, params float[] far)
    {
        var levels = new List<LodLevel>();
        var first = Graphics.SkipsFinest && far.Length > 1 ? 1 : 0;
        for (var i = first; i < far.Length; i++)
        {
            var near = i == first ? 0 : far[i - 1];
            var material = Materials.Of(shader, near, far[i]);
            // The shadow comes from the next simpler level: the difference cannot be seen on the ground, and shadows are drawn up to four times.
            var shadow = i < shadows && i + 1 < far.Length ? shape(i + 1).ToMesh(material) : null;
            levels.Add(new LodLevel(shape(i).ToMesh(material), near, far[i], i < shadows, still && i == far.Length - 1, shadow));
        }
        return new([.. levels]);
    }

    /// <summary>The model as nodes of its own, for a single thing that somebody may move.</summary>
    public Node3D ToNode(Vector4 look)
    {
        var node = new Node3D();
        foreach (var level in levels)
        {
            var part = new MeshInstance3D
            {
                Mesh = level.Mesh,
                CastShadow = level.OnlyShadow ? GeometryInstance3D.ShadowCastingSetting.ShadowsOnly : level.Shadow ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
                VisibilityRangeBegin = Math.Max(0, level.Near * (1 - LodField.Fade) / LodField.Coarseness - 25),
                VisibilityRangeEnd = level.Far / LodField.Coarseness + 25,
            };
            part.SetInstanceShaderParameter("look", look);
            node.AddChild(part);
        }
        return node;
    }
}

/// <summary>
/// A kind of thing that has a model. The model itself is made when the first one is shown, on the main thread; until then work in
/// the background only needs to know which kind it means.
/// </summary>
internal sealed class LodKind
{
    private static readonly List<LodKind> All = [];
    private readonly Func<LodModel> _make;
    private LodModel? _model;

    public LodKind(Func<LodModel> make)
    {
        _make = make;
        lock (All) All.Add(this);
    }

    public LodModel Model => _model ??= _make();

    /// <summary>Makes all models anew the next time, after the quality has changed.</summary>
    public static void ForgetAll()
    {
        lock (All)
            foreach (var kind in All) kind._model = null;
    }
}

/// <summary>Things in one area, each with its place and condition. Plain numbers, so it can be made in the background.</summary>
/// <param name="X">The middle, from which the places are counted.</param>
internal sealed class LodBatch(double x, double z)
{
    internal const int Numbers = 16; // for each thing: a transform of 3 x 4 and its look

    public double X => x;
    public double Z => z;
    /// <summary>Metres from the middle to the outermost thing.</summary>
    public float Radius { get; private set; }
    internal Dictionary<LodKind, List<float>> Things { get; } = [];
    internal List<Node> Still { get; } = [];

    /// <param name="place">Counted from the middle of the batch, but with the height in the scene.</param>
    /// <param name="look">Seed, dirt, decay and shade, see <see cref="ToLook"/>.</param>
    public void Add(LodKind kind, Transform3D place, Vector4 look)
    {
        if (!Things.TryGetValue(kind, out var numbers)) Things[kind] = numbers = [];
        var (b, o) = (place.Basis, place.Origin);
        numbers.AddRange([b.X.X, b.Y.X, b.Z.X, o.X, b.X.Y, b.Y.Y, b.Z.Y, o.Y, b.X.Z, b.Y.Z, b.Z.Z, o.Z, look.X, look.Y, look.Z, look.W]);
        Radius = Math.Max(Radius, new Vector2(o.X, o.Z).Length());
    }

    public static Vector4 ToLook(Condition c) => new((float)c.Seed, (float)c.Dirt, (float)c.Decay, (float)c.Shade);
}

/// <summary>
/// Draws many things of a few kinds, each in the level of detail that suits its own distance. The processor sorts the things near
/// the camera into one MultiMesh for each model and level whenever the camera has moved a little; the shader then fades every single
/// thing from one level into the next, so nothing depends on when the sorting happens.
/// </summary>
internal partial class LodField : Node3D
{
    private const float Step = 4;       // m that the camera moves between two sortings
    internal const float Fade = 0.14f;  // the same as in weathering.gdshaderinc
    private const int Numbers = LodBatch.Numbers;
    private const double Snap = 1024;   // m, the MultiMeshes stay this close to the camera, where the numbers are precise

    private sealed class Moving
    {
        public required LodLevel Level { get; init; }
        public required MultiMeshInstance3D[] Nodes { get; init; }
        public float[] Buffer = new float[64 * Numbers];
        public int Count;
    }

    private readonly HashSet<LodBatch> _batches = [];
    private readonly Dictionary<LodModel, Moving[]> _moving = [];
    private Vector3 _sortedAt = new(float.NaN, 0, 0);
    private float _sortedWith;

    /// <summary>More than 1 shows simple models sooner, less than 1 later.</summary>
    public static float Coarseness { get; set; } = 1;

    /// <summary>Shows a batch until it is hidden again.</summary>
    public void Show(LodBatch batch)
    {
        if (batch.Things.Count == 0 || !_batches.Add(batch)) return;
        _sortedAt.X = float.NaN;
        // Things of several kinds can look the same from afar, as pictures from one sheet do. They become one.
        var still = new Dictionary<Mesh, (LodLevel Level, List<float> Numbers)>();
        foreach (var (kind, numbers) in batch.Things)
        {
            if (!_moving.ContainsKey(kind.Model)) _moving[kind.Model] = [.. kind.Model.Levels.Where(l => !l.Still).Select(NewMoving)];
            foreach (var level in kind.Model.Levels.Where(l => l.Still))
            {
                if (!still.TryGetValue(level.Mesh, out var all)) still[level.Mesh] = all = (level, []);
                all.Numbers.AddRange(numbers);
            }
        }
        foreach (var (level, numbers) in still.Values)
        {
            var mesh = NewMesh(level.Mesh);
            mesh.InstanceCount = numbers.Count / Numbers;
            mesh.Buffer = [.. numbers];
            var node = new MultiMeshInstance3D
            {
                Multimesh = mesh,
                Position = new Vector3((float)batch.X, 0, (float)batch.Z),
                VisibilityRangeBegin = Math.Max(0, level.Near * (1 - Fade) / Coarseness - batch.Radius - 30),
                VisibilityRangeEnd = level.Far / Coarseness + batch.Radius,
                CastShadow = level.Shadow ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
            };
            AddChild(node);
            batch.Still.Add(node);
        }
    }

    public void Hide(LodBatch batch)
    {
        if (!_batches.Remove(batch)) return;
        foreach (var node in batch.Still) node.QueueFree();
        batch.Still.Clear();
        _sortedAt.X = float.NaN;
    }

    private static MultiMesh NewMesh(Mesh mesh) => new() { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = mesh };

    private Moving NewMoving(LodLevel level)
    {
        MultiMeshInstance3D Node(Mesh mesh, GeometryInstance3D.ShadowCastingSetting casts)
        {
            var node = new MultiMeshInstance3D { Multimesh = NewMesh(mesh), CastShadow = casts, Visible = false };
            AddChild(node);
            return node;
        }
        if (level.OnlyShadow) return new Moving { Level = level, Nodes = [Node(level.Mesh, GeometryInstance3D.ShadowCastingSetting.ShadowsOnly)] };
        var on = level.Shadow && level.ShadowMesh is null;
        var seen = Node(level.Mesh, on ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off);
        return new Moving
        {
            Level = level,
            Nodes = level.Shadow && level.ShadowMesh is { } shadow ? [seen, Node(shadow, GeometryInstance3D.ShadowCastingSetting.ShadowsOnly)] : [seen],
        };
    }

    public override void _Process(double delta)
    {
        if (GetViewport().GetCamera3D() is not { } camera) return;
        var eye = camera.GlobalPosition;
        // A long lens sees things as if they were closer.
        var zoom = Mathf.Tan(Mathf.DegToRad(camera.Fov / 2)) / Mathf.Tan(Mathf.DegToRad(30));
        var coarseness = Coarseness * Mathf.Min(1, zoom);
        RenderingServer.GlobalShaderParameterSet("lod_eye", new Vector4(eye.X, eye.Y, eye.Z, coarseness));
        // The shaders see the places of the engine, the things here have those of the route.
        eye = ToLocal(eye);
        // False if one of the numbers is not a number.
        if (_sortedAt.DistanceSquaredTo(eye) < Step * Step && Math.Abs(coarseness / _sortedWith - 1) < 0.03f) return;
        Sort(eye, coarseness);
    }

    private void Sort(Vector3 eye, float coarseness)
    {
        (_sortedAt, _sortedWith) = (eye, coarseness);
        var (baseX, baseZ) = (Math.Round(eye.X / Snap) * Snap, Math.Round(eye.Z / Snap) * Snap);
        foreach (var levels in _moving.Values)
            foreach (var moving in levels) moving.Count = 0;

        foreach (var batch in _batches)
        {
            var (tileX, tileZ) = ((float)(batch.X - eye.X), (float)(batch.Z - eye.Z));
            var (toBaseX, toBaseZ) = ((float)(batch.X - baseX), (float)(batch.Z - baseZ));
            var away = new Vector2(tileX, tileZ).Length() - batch.Radius;
            foreach (var (kind, numbers) in batch.Things)
                foreach (var moving in _moving[kind.Model])
                {
                    var far = moving.Level.Far / coarseness * 1.03f + Step;
                    if (away > far) continue;
                    var near = moving.Level.Near * (1 - Fade) / coarseness * 0.97f - Step;
                    var things = CollectionsMarshal.AsSpan(numbers);
                    if (moving.Buffer.Length < moving.Count * Numbers + things.Length)
                        Array.Resize(ref moving.Buffer, Math.Max(moving.Buffer.Length * 2, moving.Count * Numbers + things.Length));
                    var buffer = moving.Buffer.AsSpan();
                    for (var i = 0; i < things.Length; i += Numbers)
                    {
                        var (dx, dy, dz) = (things[i + 3] + tileX, things[i + 7] - eye.Y, things[i + 11] + tileZ);
                        var squared = dx * dx + dy * dy + dz * dz;
                        if (squared > far * far || near > 0 && squared < near * near) continue;
                        var to = buffer.Slice(moving.Count++ * Numbers, Numbers);
                        things.Slice(i, Numbers).CopyTo(to);
                        to[3] = things[i + 3] + toBaseX;
                        to[11] = things[i + 11] + toBaseZ;
                    }
                }
        }

        foreach (var levels in _moving.Values)
            foreach (var moving in levels)
                foreach (var node in moving.Nodes)
                {
                    node.Visible = moving.Count > 0;
                    if (moving.Count == 0) continue;
                    var mesh = node.Multimesh;
                    if (mesh.InstanceCount < moving.Count) mesh.InstanceCount = Math.Max(16, moving.Count * 5 / 4);
                    mesh.VisibleInstanceCount = moving.Count;
                    var size = mesh.InstanceCount * Numbers;
                    if (moving.Buffer.Length < size) Array.Resize(ref moving.Buffer, size);
                    mesh.Buffer = moving.Buffer.AsSpan(0, size).ToArray();
                    node.Position = new Vector3((float)baseX, 0, (float)baseZ);
                }
    }
}
