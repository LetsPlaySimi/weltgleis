using Godot;
using Weltgleis.Core.Looks;

namespace Weltgleis.Game;

/// <summary>
/// Makes textures that are loaded while the game runs small enough for the memory of the graphics card. <see cref="Image.Compress"/> does
/// this only in Godot's editor: the export templates of Godot 4.8 come without a compressor.
/// </summary>
internal static class Compression
{
    // What the graphics card can read. Desktops know the first ones, tablets the second. Without a screen there are none.
    private static readonly bool Desktop = RenderingServer.HasOsFeature("s3tc") && RenderingServer.HasOsFeature("rgtc");
    private static readonly bool Tablet = RenderingServer.HasOsFeature("etc2");

    /// <summary>A copy of a picture with its smaller versions in an eighth or a quarter of the memory, or null if that is not possible.</summary>
    /// <param name="image">Its format may be changed to Rgba8.</param>
    public static Image? Compress(Image image, Image.CompressSource kind)
    {
        var (width, height) = (image.GetWidth(), image.GetHeight());
        // Blocks of 4 x 4 pixels.
        if (!(Desktop || Tablet) || width % 4 != 0 || height % 4 != 0) return null;
        var (small, format) = (kind, image.DetectAlpha()) switch
        {
            // The third number of a normal follows from the other two.
            (Image.CompressSource.Normal, _) => Desktop ? (BlockFormat.Bc5, Image.Format.RgtcRg) : (BlockFormat.EacRg, Image.Format.Etc2Rg11),
            (_, Image.AlphaMode.None) => Desktop ? (BlockFormat.Bc1, Image.Format.Dxt1) : (BlockFormat.Etc2Rgb, Image.Format.Etc2Rgb8),
            _ => Desktop ? (BlockFormat.Bc3, Image.Format.Dxt5) : (BlockFormat.Etc2Rgba, Image.Format.Etc2Rgba8),
        };
        if (image.GetFormat() is not (Image.Format.Rgb8 or Image.Format.Rgba8)) image.Convert(Image.Format.Rgba8);
        var channels = image.GetFormat() == Image.Format.Rgb8 ? 3 : 4;
        var data = BlockCompression.Compress(image.GetData(), channels, width, height, image.GetMipmapCount() + 1, small);
        return Image.CreateFromData(width, height, image.HasMipmaps(), format, data);
    }
}
