using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Weltgleis.Game.Models;

/// <summary>The textures and materials that all models share. For the main thread.</summary>
internal static class Materials
{
    private const string Folder = "res://assets/materials/", Shaders = "res://shaders/";

    /// <summary>The layers of the texture stacks. The order is that of the constants in weathering.gdshaderinc.</summary>
    private static readonly string[] Layers =
        ["ballast", "concrete", "rust", "rust_dark", "asphalt", "wood", "bark_rough", "bark_smooth", "grass", "zinc", "paint", "turf", "soil", "litter"];

    private static Texture2DArray? _colours, _surfaces;
    private static readonly Dictionary<(string, Vector2, string), ShaderMaterial> Made = [];
    private static readonly Dictionary<string, Texture2D> Pictures = [];
    private static readonly Dictionary<(string, string), Shader> Variants = [];

    /// <summary>How often the size of the textures is halved, to save video memory. Takes effect with <see cref="Forget"/>.</summary>
    public static int Halvings { get; set; }

    /// <summary>What the newer effects add to the shaders, one #define for each. Empty without them. Takes effect with <see cref="Forget"/>.</summary>
    private static string Extras()
    {
        var settings = Graphics.Current;
        return string.Concat(new[]
        {
            ("RELIEF", settings.HasRelief), ("GLOSS", settings.HasGloss), ("TRANSLUCENT", settings.HasTranslucency), ("DEEP_WINDOWS", settings.HasDeepHouses), ("WILD", settings.HasWildGround), ("DEEP_BALLAST", settings.HasDeepBallast), ("MIRRORED", Graphics.MirrorsWater),
        }.Where(x => x.Item2).Select(x => $"#define {x.Item1}\n"));
    }

    /// <summary>
    /// A shader with what the newer effects add to it. Without them it is the file as it is, so that the older levels
    /// neither look different nor cost more.
    /// </summary>
    private static Shader Variant(string name)
    {
        var plain = GD.Load<Shader>($"{Shaders}{name}.gdshader");
        if (Extras() is not { Length: > 0 } extras) return plain;
        if (Variants.TryGetValue((name, extras), out var found)) return found;
        const string first = "shader_type spatial;\n";
        // Code that does not come from a file has no folder of its own in which it could look for others.
        var code = plain.Code.Replace("\r\n", "\n").Replace(first, first + extras).Replace("#include \"", "#include \"" + Shaders).Replace(Shaders + "res://", "res://");
        return Variants[(name, extras)] = new Shader { Code = code };
    }

    /// <summary>The material of a shader for one level of detail. All that ask for the same one share it.</summary>
    /// <param name="near">Metres from which on it is seen.</param>
    /// <param name="far">Metres up to which it is seen, or 0 for no limit.</param>
    /// <param name="owner">Tells materials apart that have more textures of their own.</param>
    public static ShaderMaterial Of(string shader, float near = 0, float far = 0, string owner = "")
    {
        var band = new Vector2(near, far);
        if (Made.TryGetValue((shader, band, owner), out var found)) return found;
        var material = new ShaderMaterial { Shader = Variant(shader) };
        material.SetShaderParameter("lod_band", band);
        Fill(material);
        return Made[(shader, band, owner)] = material;
    }

    /// <summary>A texture that only some models use, in the size that is wanted.</summary>
    public static Texture2D Picture(string path)
    {
        if (Pictures.TryGetValue(path, out var found)) return found;
        if (Halvings == 0) return Pictures[path] = GD.Load<Texture2D>(path);
        var texture = ResourceLoader.Load<Texture2D>(path, cacheMode: ResourceLoader.CacheMode.Ignore);
        return Pictures[path] = ImageTexture.CreateFromImage(Smaller(texture.GetImage(), Halvings));
    }

    /// <summary>Lets go of everything that was loaded. What is needed is loaded again, in the size that is wanted then.</summary>
    public static void Forget()
    {
        (_colours, _surfaces) = (null, null);
        Made.Clear();
        Pictures.Clear();
        Variants.Clear();
    }

    private static void Fill(ShaderMaterial material)
    {
        material.SetShaderParameter("colours", _colours ??= Stack("color"));
        material.SetShaderParameter("surfaces", _surfaces ??= Stack("surface"));
        material.SetShaderParameter("noise", GD.Load<Texture2D>(Folder + "noise.png"));
    }

    /// <summary>
    /// Puts the textures of all materials into one, so that a mesh can be made of several. They stay compressed, and sizes that are
    /// not wanted are left out before anything reaches the graphics card.
    /// </summary>
    private static Texture2DArray Stack(string kind)
    {
        var images = new Godot.Collections.Array<Image>();
        foreach (var layer in Layers)
        {
            var texture = ResourceLoader.Load<Texture2D>($"{Folder}{layer}_{kind}.jpg", cacheMode: ResourceLoader.CacheMode.Ignore);
            images.Add(Smaller(texture.GetImage(), Halvings));
        }
        var stack = new Texture2DArray();
        if (stack.CreateFromImages(images) is var error and not Error.Ok) GD.PushError($"The textures \"{kind}\" do not fit together: {error}.");
        GC.KeepAlive(images); // see MeshArrays
        return stack;
    }

    private static Image Smaller(Image image, int halvings)
    {
        if (halvings == 0 || !image.HasMipmaps()) return image;
        halvings = Math.Min(halvings, image.GetMipmapCount() - 3);
        return Image.CreateFromData(image.GetWidth() >> halvings, image.GetHeight() >> halvings, true, image.GetFormat(),
            image.GetData().AsSpan((int)image.GetMipmapOffset(halvings)).ToArray());
    }
}
