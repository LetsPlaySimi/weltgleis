using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Weltgleis.Core.Looks;

namespace Weltgleis.Game.Models;

/// <summary>
/// Planar reflections for rivers and lakes. The engine has none of its own, so a second camera looks at the world from below the surface, as far
/// under it as the real one is above, and water.gdshader puts its picture on the water. It draws only while water is in sight, and
/// only what stands around the one that is nearest: another lake at another height mirrors the sky alone.
/// </summary>
internal partial class WaterMirror : Node3D
{
    private const string Group = "water", Corners = "corners", Extent = "extent";
    private const int Looks = 24;            // places of a stretch of water for which it is tested whether a hill hides them
    private const double Looking = 0.15;     // s between two such tests
    // How much of the picture has to be water, as a solid angle. The screen has about 1.5, so this is some 0.6 % of it: a brook mirrors
    // the sky alone.
    private const float Worth = 0.009f;
    private const float Ahead = 900;         // m. Water that is further away mirrors the sky alone, which looks the same from there.
    // How high a stretch of water has to be on the screen, in radians. That is about 4 pixels: less is not worth drawing the world twice.
    private const float Least = 0.01f;
    // Cameras see the first 20 layers unless they are told otherwise.
    private const uint Usual = (1u << 20) - 1, SunLayer = 1u << 18, WaterLayer = 1u << 17, MirrorLayer = 1u << 24;

    private static ShaderMaterial? _water;

    /// <summary>The height of the ground at a place of the scene, so that nothing is drawn for water behind a bank.</summary>
    public static Func<Vector3, float>? Ground { get; set; }

    private readonly SubViewport _view = new()
    {
        RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled,
        UseHdr2D = true,
        HandleInputLocally = false,
        GuiDisableInput = true,
        PositionalShadowAtlasSize = 0,
        // Models may be coarser than in the picture itself.
        MeshLodThreshold = 4,
    };
    private readonly Camera3D _camera = new() { CullMask = Usual & ~SunLayer & ~WaterLayer | MirrorLayer, Current = true };
    private readonly float _share;
    private readonly DirectionalLight3D _sun, _likeSun;
    private double _sinceSearch = double.MaxValue, _sinceLook = double.MaxValue;
    private float? _height;
    private List<(MeshInstance3D Node, Aabb Place)> _waters = [];

    public WaterMirror(Godot.Environment environment, DirectionalLight3D sun)
    {
        _share = Graphics.Current.ReflectionsShown == Reflections.Everything ? 0.6f : 0.5f;
        var plain = (Godot.Environment)environment.Duplicate();
        (plain.SsaoEnabled, plain.SsilEnabled, plain.SsrEnabled, plain.VolumetricFogEnabled, plain.AdjustmentEnabled) = (false, false, false, false, false);
        // The picture becomes light again, and only then the whole is fitted to the screen.
        (plain.TonemapMode, plain.TonemapExposure) = (Godot.Environment.ToneMapper.Linear, 1);
        (_camera.Environment, _camera.Compositor) = (plain, new Compositor());
        // Shadows would have to be drawn a second time and cost more than all the rest. The mirrored world has a sun without them.
        sun.Layers = SunLayer;
        _sun = sun;
        _likeSun = new() { LightColor = sun.LightColor, LightEnergy = sun.LightEnergy * 0.8f, SkyMode = DirectionalLight3D.SkyModeEnum.LightOnly, ShadowEnabled = false, Layers = MirrorLayer };
        ProcessPriority = 10;
    }

    /// <summary>The material of water, and the place where <see cref="WaterMirror"/> finds it.</summary>
    public static void Prepare(MeshInstance3D water)
    {
        if (_water is null)
        {
            _water = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/water.gdshader") };
            _water.SetShaderParameter("noise", GD.Load<Texture2D>("res://assets/materials/noise.png"));
        }
        water.MaterialOverride = _water;
        water.Layers = WaterLayer;
        water.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        water.AddToGroup(Group);
        if (water.Mesh.SurfaceGetArrays(0)[(int)Mesh.ArrayType.Vertex].AsVector3Array() is not { Length: > 0 } all) return;
        water.SetMeta(Corners, Enumerable.Range(0, Looks).Select(i => all[i * (all.Length - 1) / (Looks - 1)]).ToArray());
        // Triangles that are seen from above and lie next to each other.
        water.SetMeta(Extent, Enumerable.Range(0, all.Length / 3).Sum(i => (all[3 * i + 1] - all[3 * i]).Cross(all[3 * i + 2] - all[3 * i]).Length() / 2));
    }

    public static void Forget() => _water = null;

    public override void _Ready()
    {
        AddChild(_view);
        _view.AddChild(_camera);
        AddChild(_likeSun);
        _likeSun.GlobalBasis = _sun.GlobalBasis;
    }

    public override void _ExitTree() => _water?.SetShaderParameter("mirrored", default);

    public override void _Process(double delta)
    {
        if (GetViewport().GetCamera3D() is not { } eye) return;
        // Tiles come and go while the train runs.
        if ((_sinceSearch += delta) > 0.5 || _waters.Any(w => !IsInstanceValid(w.Node)))
        {
            _sinceSearch = 0;
            _sinceLook = double.MaxValue;
            _waters = [.. GetTree().GetNodesInGroup(Group).OfType<MeshInstance3D>().Where(n => !n.IsQueuedForDeletion()).Select(n => (n, n.GetAabb()))];
        }
        if ((_sinceLook += delta) > Looking) (_sinceLook, _height) = (0, HeightOfNearest(eye));
        var height = _height;
        _view.RenderTargetUpdateMode = height is null ? SubViewport.UpdateMode.Disabled : SubViewport.UpdateMode.Always;
        _water?.SetShaderParameter("seen", height is null ? 0 : 1);
        if (height is not { } level) return;

        var size = (Vector2I)(GetViewport().GetVisibleRect().Size * _share);
        if (_view.Size != size) _view.Size = size;
        _water?.SetShaderParameter("mirrored", _view.GetTexture());
        RenderingServer.GlobalShaderParameterSet("mirror_height", level);
        // A mirrored camera would turn all faces inside out. Exchanging left and right makes it a usual one again, and the shader
        // exchanges them back.
        var (basis, at) = (eye.GlobalBasis.Orthonormalized(), eye.GlobalPosition);
        static Vector3 Down(Vector3 v) => v with { Y = -v.Y };
        _camera.GlobalTransform = new Transform3D(new Basis(-Down(basis.X), Down(basis.Y), Down(basis.Z)), at with { Y = 2 * level - at.Y });
        (_camera.Fov, _camera.KeepAspect, _camera.Near, _camera.Far) = (eye.Fov, eye.KeepAspect, Math.Max(eye.Near, 0.2f), Math.Min(eye.Far, 1500));
    }

    /// <summary>The height of the nearest water that can be seen, or null if there is none or too little.</summary>
    private float? HeightOfNearest(Camera3D eye)
    {
        var planes = eye.GetFrustum();
        float? height = null;
        var (nearest, seen) = (Ahead, 0f);
        foreach (var (node, own) in _waters)
        {
            var place = new Aabb(node.GlobalPosition + own.Position, own.Size);
            var away = eye.GlobalPosition.DistanceTo(eye.GlobalPosition.Clamp(place.Position, place.End));
            if (away >= Ahead || HeightOnScreen(eye.GlobalPosition.Y - place.End.Y, away, place.Size.X + place.Size.Z) < Least || planes.Any(p => IsBeyond(p, place))) continue;
            var (above, share) = (eye.GlobalPosition.Y - place.End.Y, node.GetMeta(Extent, 0).AsSingle() / Looks);
            var area = 0f;
            foreach (var corner in node.GetMeta(Corners, Array.Empty<Vector3>()).AsVector3Array())
            {
                var at = node.GlobalPosition + corner;
                // As small as the water looks from here: flat, and far away.
                if (!eye.IsPositionBehind(at) && IsInSight(eye.GlobalPosition, at)) area += share * above / Mathf.Pow(Math.Max(eye.GlobalPosition.DistanceTo(at), 10), 3);
            }
            if (area <= 0) continue;
            seen += area;
            if (away < nearest) (nearest, height) = (away, place.End.Y);
        }
        return seen < Worth ? null : height;
    }

    /// <summary>Whether the ground leaves the line between two places free.</summary>
    private static bool IsInSight(Vector3 eye, Vector3 water)
    {
        const int steps = 14;
        const float spare = 0.7f; // m, because the ground is not measured everywhere
        if (Ground is not { } ground) return true;
        for (var i = 1; i < steps; i++)
        {
            var at = eye.Lerp(water, (float)i / steps);
            if (ground(at) > at.Y + spare) return false;
        }
        return true;
    }

    /// <summary>How high flat water looks from above, in radians.</summary>
    private static float HeightOnScreen(float above, float away, float length) => above <= 0 ? 0 : above / Math.Max(away, 1) - above / (away + length);

    // The normals of the planes of a camera point outwards.
    private static bool IsBeyond(Plane plane, Aabb place)
    {
        var closest = new Vector3(plane.Normal.X > 0 ? place.Position.X : place.End.X, plane.Normal.Y > 0 ? place.Position.Y : place.End.Y, plane.Normal.Z > 0 ? place.Position.Z : place.End.Z);
        return plane.IsPointOver(closest);
    }
}
