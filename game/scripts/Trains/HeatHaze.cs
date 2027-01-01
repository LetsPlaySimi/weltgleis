using System;
using Godot;
using Weltgleis.Core.Looks;

namespace Weltgleis.Game.Trains;

/// <summary>
/// The air that shimmers above one exhaust. It reads the picture drawn so far, for which the engine makes a copy, so it is left out without the
/// renderer Forward+ and where it is too weak or too far away to be seen. Lengths and speeds were chosen by eye.
/// </summary>
internal sealed partial class HeatHaze : MeshInstance3D
{
    private const float FarthestSeen = 140; // m, as in haze.gdshader
    private const float Rise = 4;           // m/s of the air above the exhaust
    private const float Repeats = 40;       // m after which the noise in the shader begins again

    private readonly ShaderMaterial _look = new() { Shader = GD.Load<Shader>("res://shaders/haze.gdshader"), RenderPriority = -10 };
    private float _risen;

    public HeatHaze()
    {
        _look.SetShaderParameter("noise", GD.Load<Texture2D>("res://assets/materials/noise.png"));
        Mesh = new QuadMesh { Size = Vector2.One, CenterOffset = new Vector3(0, 0.5f, 0), Material = _look };
        // The card turns to the eye, so it needs more room than it has itself.
        CustomAabb = new Aabb(new Vector3(-2, -0.5f, -2), new Vector3(4, 2, 4));
        CastShadow = ShadowCastingSetting.Off;
        VisibilityRangeEnd = FarthestSeen;
        Visible = false;
    }

    /// <param name="place">Of the exhaust, in the coordinates of the route.</param>
    /// <param name="heat">From 0 to 1.</param>
    /// <param name="train">Its velocity.</param>
    public void Update(double delta, Vector3 place, double heat, Vector3 train, Vector3 wind)
    {
        var speed = train.Length();
        // The wind of the ride mixes the hot air with cold. Where motion blur begins nothing is left, or there could be a sharp patch in it.
        var strength = (float)(heat / (1 + speed / 12) * Math.Clamp(2 - 2 * speed / Shutter.From, 0, 1));
        Visible = strength > 0.03f;
        _risen = Mathf.PosMod(_risen + (float)delta * (Rise + speed * 0.5f), Repeats);
        if (!Visible) return;
        var along = new Vector3(0, 2.8f / (1 + speed / 20), 0) + ((wind - train) * 0.12f).LimitLength(4);
        Transform = new Transform3D(new Basis(Vector3.Right, along, Vector3.Back), place);
        _look.SetShaderParameter("strength", strength);
        _look.SetShaderParameter("risen", _risen);
    }
}
