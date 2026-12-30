using System.Buffers.Binary;
using System.Text.Json;

namespace Weltgleis.Geo.Packs;

/// <summary>Looks into models and pictures without showing them, to keep broken and oversized ones out.</summary>
public static class PackFiles
{
    public const long LargestFile = 10_000_000, LargestPack = 40_000_000; // bytes
    public const int MostTriangles = 150_000, LargestPicture = 4096;       // pixels on a side

    private static readonly string[] KnownExtensions =
    [
        "KHR_materials_unlit", "KHR_materials_emissive_strength", "KHR_texture_transform", "KHR_materials_specular",
        "KHR_materials_ior", "KHR_materials_clearcoat", "KHR_materials_transmission", "KHR_materials_volume",
    ];

    /// <summary>What is wrong with a file, or nothing.</summary>
    public static IEnumerable<string> Problems(string name, byte[] content, long largest = LargestFile)
    {
        if (content.Length > largest) return [$"{name} is larger than {largest / 1_000_000} MB."];
        try
        {
            return Path.GetExtension(name) switch
            {
                ".glb" => Model(name, content),
                ".png" or ".jpg" or ".webp" => Picture(name, content),
                _ => [$"{name}: only .glb, .png, .jpg and .webp are possible."],
            };
        }
        catch (Exception e) when (e is ArgumentException or JsonException or InvalidOperationException or KeyNotFoundException
            or IndexOutOfRangeException or FormatException or OverflowException)
        {
            return [$"{name} is damaged."];
        }
    }

    private static List<string> Picture(string name, byte[] content)
    {
        if (SizeOf(content) is not var (kind, width, height) || kind != Path.GetExtension(name)) return [$"{name} is not a {Path.GetExtension(name)} picture."];
        return width < 1 || height < 1 || width > LargestPicture || height > LargestPicture
            ? [$"{name} has {width} x {height} pixels, at most {LargestPicture} on each side are possible."] : [];
    }

    private static List<string> Model(string name, byte[] content)
    {
        var problems = new List<string>();
        if (content.Length < 20 || BinaryPrimitives.ReadUInt32LittleEndian(content) != 0x46546C67 || BinaryPrimitives.ReadUInt32LittleEndian(content.AsSpan(4)) != 2
            || BinaryPrimitives.ReadUInt32LittleEndian(content.AsSpan(8)) != content.Length || BinaryPrimitives.ReadUInt32LittleEndian(content.AsSpan(16)) != 0x4E4F534A)
            return [$"{name} is not a binary glTF 2.0 file."];
        var length = BinaryPrimitives.ReadInt32LittleEndian(content.AsSpan(12));
        using var document = JsonDocument.Parse(content.AsMemory(20, length));
        var root = document.RootElement;
        IEnumerable<JsonElement> List(string key) => root.TryGetProperty(key, out var list) ? list.EnumerateArray() : [];

        // Everything has to be inside: a model must not reach for other files on the player's computer or on the internet.
        if (List("buffers").Concat(List("images")).Any(b => b.TryGetProperty("uri", out _)))
            problems.Add($"{name} refers to other files. Export it with everything inside.");
        if (List("extensionsRequired").Select(e => e.GetString()!).Except(KnownExtensions).FirstOrDefault() is { } unknown)
            problems.Add($"{name} needs the glTF extension {unknown}, which the game does not have.");

        var accessors = List("accessors").Select(a => a.GetProperty("count").GetInt64()).ToList();
        var triangles = List("meshes").SelectMany(m => m.GetProperty("primitives").EnumerateArray()).Sum(p =>
            (p.TryGetProperty("indices", out var indices) ? accessors[indices.GetInt32()]
                : accessors[p.GetProperty("attributes").GetProperty("POSITION").GetInt32()]) / 3);
        if (triangles > MostTriangles) problems.Add($"{name} has {triangles} triangles, at most {MostTriangles} are possible.");
        if (triangles < 1) problems.Add($"{name} is empty.");

        var data = 20 + length + 8;
        var views = List("bufferViews").Select(v => (Offset: v.TryGetProperty("byteOffset", out var o) ? o.GetInt32() : 0, Length: v.GetProperty("byteLength").GetInt32())).ToList();
        foreach (var image in List("images"))
        {
            if (!image.TryGetProperty("bufferView", out var view)) continue;
            var (offset, size) = views[view.GetInt32()];
            if (SizeOf(content.AsSpan(data + offset, size)) is not var (_, width, height)) problems.Add($"{name} has a texture that is not a PNG, JPEG or WebP picture.");
            else if (width > LargestPicture || height > LargestPicture)
                problems.Add($"{name} has a texture of {width} x {height} pixels, at most {LargestPicture} on each side are possible.");
        }
        return problems;
    }

    /// <summary>The kind and size of a picture from its first bytes, or null if it is none.</summary>
    private static (string Kind, int Width, int Height)? SizeOf(ReadOnlySpan<byte> b)
    {
        if (b.Length > 24 && b[..8].SequenceEqual((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]))
            return (".png", BinaryPrimitives.ReadInt32BigEndian(b[16..]), BinaryPrimitives.ReadInt32BigEndian(b[20..]));
        if (b.Length > 30 && b[..4].SequenceEqual("RIFF"u8) && b.Slice(8, 4).SequenceEqual("WEBP"u8))
        {
            if (b.Slice(12, 4).SequenceEqual("VP8X"u8)) return (".webp", 1 + b[24] + (b[25] << 8) + (b[26] << 16), 1 + b[27] + (b[28] << 8) + (b[29] << 16));
            if (b.Slice(12, 4).SequenceEqual("VP8L"u8))
            {
                var bits = BinaryPrimitives.ReadUInt32LittleEndian(b[21..]);
                return (".webp", (int)(bits & 0x3FFF) + 1, (int)(bits >> 14 & 0x3FFF) + 1);
            }
            return (".webp", BinaryPrimitives.ReadUInt16LittleEndian(b[26..]) & 0x3FFF, BinaryPrimitives.ReadUInt16LittleEndian(b[28..]) & 0x3FFF);
        }
        if (b.Length < 4 || b[0] != 0xFF || b[1] != 0xD8) return null;
        for (var i = 2; i + 9 < b.Length && b[i] == 0xFF;)
        {
            var marker = b[i + 1];
            if (marker == 0xFF) i++;
            // The frame headers are the only ones with the size. C4, C8 and CC are something else.
            else if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
                return (".jpg", BinaryPrimitives.ReadUInt16BigEndian(b[(i + 7)..]), BinaryPrimitives.ReadUInt16BigEndian(b[(i + 5)..]));
            else i += 2 + BinaryPrimitives.ReadUInt16BigEndian(b[(i + 2)..]);
        }
        return null;
    }
}
