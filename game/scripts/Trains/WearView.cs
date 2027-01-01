using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Weltgleis.Core.Looks;
using Weltgleis.Geo.Trains;

namespace Weltgleis.Game.Trains;

/// <summary>
/// Puts dirt and wear on the vehicles of a train, on any model and without its help: each of its materials is replaced
/// by one that looks the same but also knows where on the vehicle a place is. See shaders/vehicle.gdshaderinc and wear.gdshaderinc.
/// </summary>
internal static class WearView
{
    private const string Worn = "worn";
    private const string Paint = "paint"; // what the material of the outside is called in every model, see docs/train-format.md
    private static readonly Dictionary<string, Shader> Shaders = [];

    /// <summary>What dirt has to know about a vehicle.</summary>
    /// <param name="Seat">Half the length over the buffers and half the distance of the bogies.</param>
    public readonly record struct Coat(VehicleForm Form, VehicleWear Wear, Vector2 Seat, SheetMetal Metal = default);

    /// <summary>Covers a part and everything below it.</summary>
    /// <param name="place">Where the part is on the vehicle: X to the right, Y above the rails, Z from the middle to the rear.</param>
    public static void Cover(Node3D part, Transform3D place, Coat coat, bool cab = false)
    {
        cab |= part.Name.ToString() is VehicleFiles.FrontCab or VehicleFiles.RearCab;
        // Lamps and screens have a material of their own in place of that of the model.
        if (part is MeshInstance3D { Mesh: not null, MaterialOverride: null } mesh) Cover(mesh, place, coat, cab);
        foreach (var child in part.GetChildren().OfType<Node3D>()) Cover(child, place * child.Transform, coat, cab);
    }

    private static void Cover(MeshInstance3D mesh, Transform3D place, Coat coat, bool cab)
    {
        var any = false;
        for (var i = 0; i < mesh.Mesh.GetSurfaceCount(); i++)
        {
            if (mesh.GetActiveMaterial(i) is not StandardMaterial3D material || Of(material) is not { } worn) continue;
            mesh.SetSurfaceOverrideMaterial(i, worn);
            any = true;
        }
        if (!any) return;
        var (basis, origin, form, wear) = (place.Basis, place.Origin, coat.Form, coat.Wear);
        void Set(string name, double x, double y, double z, double w) => mesh.SetInstanceShaderParameter(name, new Vector4((float)x, (float)y, (float)z, (float)w));
        Set("wear_x", basis.X.X, basis.Y.X, basis.Z.X, origin.X);
        Set("wear_y", basis.X.Y, basis.Y.Y, basis.Z.Y, origin.Y);
        Set("wear_z", basis.X.Z, basis.Y.Z, basis.Z.Z, origin.Z);
        Set("wear_form", coat.Seat.X, coat.Seat.Y, form.SideLow, form.SideTop);
        Set("wear_more", form.HalfWidth, form.Floor, cab ? 1 : 0, wear.Seed);
        Set("wear_dirt", wear.Sides, wear.Frame, wear.Roof, wear.Ends);
        Set("wear_marks", wear.Glass, wear.Scratches, wear.Floor, wear.Buffers);
        if (Graphics.Current.HasUnevenMetal) Set("wear_metal", coat.Metal.Fields, coat.Metal.Dents, 0, 0);
    }

    /// <summary>The same material with dirt, or null if it cannot have any. All vehicles share it.</summary>
    private static ShaderMaterial? Of(StandardMaterial3D material)
    {
        // What shines by itself, whatever the light is, has no surface that could be dirty.
        if (material.ShadingMode == BaseMaterial3D.ShadingModeEnum.Unshaded) return null;
        var code = CodeFor(material);
        if (!Shaders.TryGetValue(code, out var shader)) Shaders[code] = shader = new Shader { Code = code };
        // Made before, unless other settings ask for another shader now.
        if (material.HasMeta(Worn) && material.GetMeta(Worn).As<ShaderMaterial>() is { } made && made.Shader == shader) return made;
        var worn = new ShaderMaterial { Shader = shader, RenderPriority = material.RenderPriority };
        void Set(string name, Variant value) => worn.SetShaderParameter(name, value);
        void Picture(string name, BaseMaterial3D.TextureParam slot)
        {
            if (material.GetTexture(slot) is { } texture) Set(name, texture);
        }

        Set("base_colour", material.AlbedoColor);
        Set("base_specular", material.MetallicSpecular);
        Set("base_roughness", material.Roughness);
        Set("base_metallic", material.Metallic);
        Set("roughness_channel", Channel(material.RoughnessTextureChannel));
        Set("metallic_channel", Channel(material.MetallicTextureChannel));
        Set("uv_scale", material.Uv1Scale);
        Set("uv_offset", material.Uv1Offset);
        Picture("texture_albedo", BaseMaterial3D.TextureParam.Albedo);
        Picture("texture_roughness", BaseMaterial3D.TextureParam.Roughness);
        Picture("texture_metallic", BaseMaterial3D.TextureParam.Metallic);
        if (material.NormalEnabled)
        {
            Picture("texture_normal", BaseMaterial3D.TextureParam.Normal);
            Set("normal_scale", material.NormalScale);
        }
        if (material.AOEnabled)
        {
            Picture("texture_shade", BaseMaterial3D.TextureParam.AmbientOcclusion);
            Set("shade_channel", Channel(material.AOTextureChannel));
            Set("shade_light", material.AOLightAffect);
        }
        if (material.EmissionEnabled)
        {
            Picture("texture_emission", BaseMaterial3D.TextureParam.Emission);
            Set("emission", material.Emission);
            Set("emission_energy", material.EmissionEnergyMultiplier);
            Set("emission_multiplies", material.EmissionOperator == BaseMaterial3D.EmissionOperatorEnum.Multiply);
            Set("emission_has_picture", material.GetTexture(BaseMaterial3D.TextureParam.Emission) is not null);
        }
        if (material.Transparency == BaseMaterial3D.TransparencyEnum.AlphaScissor) Set("scissor", material.AlphaScissorThreshold);
        Set("wear_noise", GD.Load<Texture2D>("res://assets/materials/noise.png"));
        material.SetMeta(Worn, worn);
        return worn;
    }

    /// <summary>The first lines of the shader, which say what the material has.</summary>
    private static string CodeFor(StandardMaterial3D material)
    {
        var clear = material.Transparency is not (BaseMaterial3D.TransparencyEnum.Disabled or BaseMaterial3D.TransparencyEnum.AlphaScissor);
        // The driver sees the dirt on the windows as well.
        var through = clear && material.CullMode == BaseMaterial3D.CullModeEnum.Back;
        var cull = material.CullMode switch { _ when through => "cull_disabled", BaseMaterial3D.CullModeEnum.Disabled => "cull_disabled", BaseMaterial3D.CullModeEnum.Front => "cull_front", _ => "cull_back" };
        var paint = material.ResourceName == Paint;
        var defines = new[]
        {
            ("SHINY", paint && Graphics.Current.HasShinyPaint), ("UNEVEN", paint && Graphics.Current.HasUnevenMetal),
            ("HAS_NORMAL", material.NormalEnabled), ("HAS_SHADE", material.AOEnabled), ("SHADE_ON_UV2", material.AOOnUV2), ("HAS_EMISSION", material.EmissionEnabled),
            ("HAS_CORNERS", material.VertexColorUseAsAlbedo), ("HAS_SRGB_CORNERS", material.VertexColorUseAsAlbedo && material.VertexColorIsSrgb),
            ("HAS_ALPHA", clear), ("SEEN_THROUGH", through), ("HAS_SCISSOR", material.Transparency == BaseMaterial3D.TransparencyEnum.AlphaScissor),
        };
        return $"shader_type spatial;\nrender_mode blend_mix, {(material.Transparency == BaseMaterial3D.TransparencyEnum.AlphaDepthPrePass ? "depth_prepass_alpha" : "depth_draw_opaque")}, {cull};\n"
            + string.Concat(defines.Where(d => d.Item2).Select(d => $"#define {d.Item1}\n")) + "#include \"res://shaders/vehicle.gdshaderinc\"\n";
    }

    private static Vector4 Channel(BaseMaterial3D.TextureChannel channel) => channel switch
    {
        BaseMaterial3D.TextureChannel.Red => new(1, 0, 0, 0),
        BaseMaterial3D.TextureChannel.Green => new(0, 1, 0, 0),
        BaseMaterial3D.TextureChannel.Blue => new(0, 0, 1, 0),
        BaseMaterial3D.TextureChannel.Alpha => new(0, 0, 0, 1),
        _ => new(1 / 3f, 1 / 3f, 1 / 3f, 0),
    };

    // ---- The shape of a model

    /// <summary>Finds the walls and the floor of a vehicle. Reads all of its faces, so it belongs into the background.</summary>
    public static VehicleForm FormOf(Node3D body) => VehicleForm.Of(Faces(body, body.Transform));

    private static IEnumerable<VehicleForm.Face> Faces(Node3D part, Transform3D place)
    {
        if (part is MeshInstance3D { Mesh: ArrayMesh mesh })
            for (var i = 0; i < mesh.GetSurfaceCount(); i++)
            {
                var arrays = mesh.SurfaceGetArrays(i);
                var points = Array.ConvertAll(arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array(), p => Own(place * p));
                var normals = arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
                var corners = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
                if (normals.Length != points.Length) continue;
                for (var k = 0; k + 2 < (corners.Length > 0 ? corners.Length : points.Length); k += 3)
                {
                    var (a, b, c) = corners.Length > 0 ? (corners[k], corners[k + 1], corners[k + 2]) : (k, k + 1, k + 2);
                    yield return new(points[a], points[b], points[c], Own((place.Basis * (normals[a] + normals[b] + normals[c])).Normalized()));
                }
            }
        foreach (var child in part.GetChildren().OfType<Node3D>())
            foreach (var face in Faces(child, place * child.Transform)) yield return face;
    }

    private static System.Numerics.Vector3 Own(Vector3 v) => new(v.X, v.Y, v.Z);
}
