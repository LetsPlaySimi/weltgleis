using Godot;
using Weltgleis.Core.Track;

namespace Weltgleis.Game;

/// <summary>Small helpers for building the placeholder geometry.</summary>
internal static class Draw
{
    public static StandardMaterial3D Material(Color colour, float roughness = 0.8f) =>
        new() { AlbedoColor = colour, Roughness = roughness };

    public static MeshInstance3D Box(Node3D parent, Vector3 size, Vector3 position, Material material)
    {
        var box = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = size, Material = material },
            Position = position,
        };
        parent.AddChild(box);
        return box;
    }

    /// <summary>Where a pose of the track is in the scene. Local +X is right of the track, -Z is ahead.</summary>
    public static Transform3D ToTransform(TrackPose pose) => new(
        new Basis(Vector3.Up, (float)pose.Heading) * new Basis(Vector3.Right, (float)System.Math.Atan(pose.Gradient)),
        new Vector3((float)pose.X, (float)pose.Y, (float)pose.Z));
}
