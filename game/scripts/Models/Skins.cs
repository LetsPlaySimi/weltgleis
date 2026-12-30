using Godot;
using Weltgleis.Core.Looks;
using Weltgleis.Core.Network;

namespace Weltgleis.Game.Models;

/// <summary>What the surface of something that is built is made of. The order is that of the constants in built.gdshader.</summary>
internal enum Finish { Paint, Concrete, Plaster, Brick, Tiles, Tar, Asphalt, Gravel, Stone, Sheet, Wood }

/// <summary>
/// The materials of houses, roads, walls, bridges and what else is made of plain faces with a colour. In the plain look they show just
/// this colour, otherwise the shader adds what the surface is made of. The colour stays the same on average.
/// </summary>
internal static class Skins
{
    /// <summary>The plain look: each corner has its colour.</summary>
    public static readonly StandardMaterial3D Flat = new() { VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Roughness = 0.95f };

    /// <summary>For meshes with a colour in each corner, see <see cref="With"/>.</summary>
    public static Material Painted => Graphics.Current.Buildings ? Materials.Of("built") : Flat;

    private static readonly StandardMaterial3D FlatTwoSided = new() { VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Roughness = 1, CullMode = BaseMaterial3D.CullModeEnum.Disabled };

    /// <summary>The same for faces that are seen from both sides.</summary>
    public static Material TwoSided => Graphics.Current.Buildings ? Materials.Of("built") : FlatTwoSided;

    /// <summary>Where a corner is on its face: metres along it and up, counted from another corner.</summary>
    public static Vector2 OnFace(Vector3 normal, Vector3 from, Vector3 corner)
    {
        var along = Mathf.Abs(normal.Y) > 0.99f ? Vector3.Right : new Vector3(normal.Z, 0, -normal.X).Normalized();
        return new((corner - from).Dot(along), (corner - from).Dot(normal.Cross(along)));
    }

    /// <summary>The colour of a corner that also says what the surface is made of. The plain look does not see the difference.</summary>
    public static Color With(Color colour, Finish finish) => colour with { A = 1 - (int)finish / 16f };

    /// <summary>For things in one colour.</summary>
    /// <param name="boxes">Whether the mesh is a cube that is stretched to the size of the thing.</param>
    public static Material Of(Color colour, float roughness, Finish finish, bool boxes = false)
    {
        if (!Graphics.Current.Buildings) return new StandardMaterial3D { AlbedoColor = colour, Roughness = roughness, CullMode = boxes ? BaseMaterial3D.CullModeEnum.Back : BaseMaterial3D.CullModeEnum.Disabled };
        var material = Materials.Of("built", owner: $"{finish} {colour.ToHtml()} {boxes}");
        material.SetShaderParameter("tint", colour);
        material.SetShaderParameter("skin", (int)finish);
        material.SetShaderParameter("boxes", boxes);
        return material;
    }

    /// <summary>Tells the shaders where on the globe the scene is, so that patterns on the ground stay in their place.</summary>
    /// <param name="origin">What the coordinates of the route are at the origin of the engine, see <see cref="WorldOrigin"/>.</param>
    public static void SetGlobe(GeoFrame frame, Vector3 origin = default)
    {
        var (east, north) = frame.Surface(new Point(origin.X, origin.Z));
        var (east1, _) = frame.Surface(new Point(origin.X + 1000, origin.Z));
        RenderingServer.GlobalShaderParameterSet("globe",
            new Vector4((float)(east - SurfaceGrid.WholePeriods(east)), (float)(north - SurfaceGrid.WholePeriods(north)), (float)((east1 - east) / 1000), 1));
    }
}
