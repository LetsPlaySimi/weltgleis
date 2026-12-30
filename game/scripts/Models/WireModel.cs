using System.Collections.Generic;
using Godot;

namespace Weltgleis.Game.Models;

/// <summary>The wires of the overhead line. wire.gdshader gives them their thickness.</summary>
internal static class WireModel
{
    /// <param name="across">The diameter in metres.</param>
    public static void Add(ModelBuilder to, Vector3 from, Vector3 until, float across)
    {
        const int sides = 3;
        var axis = (until - from).Normalized();
        var right = axis.Cross(Mathf.Abs(axis.Y) > 0.9f ? Vector3.Right : Vector3.Up).Normalized();
        var up = right.Cross(axis);
        var ids = new int[2, sides];
        for (var end = 0; end < 2; end++)
            for (var k = 0; k < sides; k++)
            {
                var normal = right * Mathf.Cos(Mathf.Tau * k / sides) + up * Mathf.Sin(Mathf.Tau * k / sides);
                // A little radius here only so that the sides can be told apart.
                ids[end, k] = to.Vertex((end == 0 ? from : until) + normal * 0.0002f, normal, Vector2.Zero);
                to.Height(ids[end, k], across / 2);
            }
        for (var k = 0; k < sides; k++) to.Quad(ids[0, k], ids[0, (k + 1) % sides], ids[1, (k + 1) % sides], ids[1, k]);
    }

    private static ShaderMaterial? _material;

    public static MeshInstance3D ToNode(ModelBuilder wires) => new()
    {
        Mesh = wires.ToShape().ToMesh(_material ??= new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/wire.gdshader") }),
        CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        ExtraCullMargin = 2,
    };
}
