using System.Buffers.Binary;
using Weltgleis.Core.Looks;

namespace Weltgleis.Core.Tests.Looks;

public class BlockCompressionTests
{
    /// <summary>Which channels a format keeps.</summary>
    private static int[] ChannelsOf(BlockFormat format) => format switch
    {
        BlockFormat.Bc1 or BlockFormat.Etc2Rgb => [0, 1, 2],
        BlockFormat.Bc5 or BlockFormat.EacRg => [0, 1],
        _ => [0, 1, 2, 3],
    };

    private static byte[] Picture(int width, int height, Func<int, int, (int R, int G, int B, int A)> colour)
    {
        var rgba = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var (r, g, b, a) = colour(x, y);
                var i = (y * width + x) * 4;
                (rgba[i], rgba[i + 1], rgba[i + 2], rgba[i + 3]) = ((byte)r, (byte)g, (byte)b, (byte)a);
            }
        return rgba;
    }

    private static byte[] ThereAndBack(byte[] rgba, int width, int height, BlockFormat format)
    {
        var small = new byte[BlockCompression.SizeOf(width, height, format)];
        BlockCompression.Compress(rgba, 4, width, height, format, small);
        return BlockDecoder.Decode(small, width, height, format);
    }

    /// <summary>The largest difference of any pixel, and how much of the signal is left in dB (PSNR).</summary>
    private static (int Largest, double Quality) Compare(byte[] rgba, byte[] other, BlockFormat format)
    {
        var channels = ChannelsOf(format);
        var differences = Enumerable.Range(0, rgba.Length / 4).SelectMany(i => channels.Select(c => Math.Abs(rgba[i * 4 + c] - other[i * 4 + c]))).ToList();
        var mean = differences.Average(d => (double)d * d);
        return (differences.Max(), mean == 0 ? 99 : 10 * Math.Log10(255 * 255 / mean));
    }

    [Theory]
    [InlineData(BlockFormat.Bc1, 8)]
    [InlineData(BlockFormat.Etc2Rgb, 8)]
    [InlineData(BlockFormat.Bc3, 4)]
    [InlineData(BlockFormat.Bc5, 4)]
    [InlineData(BlockFormat.Etc2Rgba, 4)]
    [InlineData(BlockFormat.EacRg, 4)]
    public void Takes_a_quarter_or_an_eighth_of_the_memory(BlockFormat format, int times)
    {
        Assert.Equal(64 * 32 * 4 / times, BlockCompression.SizeOf(64, 32, format));
        // The smallest versions for the distance still take a whole block.
        Assert.Equal(BlockCompression.BytesPerBlock(format), BlockCompression.SizeOf(1, 1, format));
        Assert.Equal(2 * BlockCompression.BytesPerBlock(format), BlockCompression.SizeOf(5, 4, format));
    }

    [Theory]
    [InlineData(BlockFormat.Bc1, 4)]
    [InlineData(BlockFormat.Bc3, 4)]
    [InlineData(BlockFormat.Bc5, 0)]
    [InlineData(BlockFormat.Etc2Rgb, 2)]
    [InlineData(BlockFormat.Etc2Rgba, 2)]
    [InlineData(BlockFormat.EacRg, 0)]
    public void A_painted_surface_keeps_its_colour(BlockFormat format, int allowed)
    {
        // Every grey, and colours of which each channel has another value.
        for (var value = 0; value < 256; value++)
        {
            var colour = (value, 255 - value, value * 7 % 256, value * 3 % 256);
            Assert.InRange(Compare(Picture(4, 4, (_, _) => colour), ThereAndBack(Picture(4, 4, (_, _) => colour), 4, 4, format), format).Largest, 0, allowed);
            var grey = Picture(4, 4, (_, _) => (value, value, value, 255));
            Assert.InRange(Compare(grey, ThereAndBack(grey, 4, 4, format), format).Largest, 0, allowed);
        }
    }

    [Theory]
    [InlineData(BlockFormat.Bc1, 38)]
    [InlineData(BlockFormat.Bc3, 38)]
    [InlineData(BlockFormat.Bc5, 48)]
    [InlineData(BlockFormat.Etc2Rgb, 40)]
    [InlineData(BlockFormat.Etc2Rgba, 40)]
    [InlineData(BlockFormat.EacRg, 46)]
    public void A_smooth_surface_stays_smooth(BlockFormat format, double least)
    {
        var picture = Picture(128, 128, (x, y) => (x * 2, 255 - y * 2, (x + y) / 2, 255 - x));
        Assert.InRange(Compare(picture, ThereAndBack(picture, 128, 128, format), format).Quality, least, 99);
    }

    [Theory]
    [InlineData(BlockFormat.Bc1, 34)]
    [InlineData(BlockFormat.Bc3, 34)]
    [InlineData(BlockFormat.Bc5, 40)]
    // They can make a pixel darker, but not change its colour with it.
    [InlineData(BlockFormat.Etc2Rgb, 31)]
    [InlineData(BlockFormat.Etc2Rgba, 31)]
    [InlineData(BlockFormat.EacRg, 40)]
    public void A_rough_surface_is_still_recognised(BlockFormat format, double least)
    {
        // Rust: one colour, brighter and darker at random.
        var random = new Random(5);
        var picture = Picture(128, 128, (_, _) =>
        {
            var light = 0.6 + 0.5 * random.NextDouble();
            return ((int)(150 * light), (int)(90 * light), (int)(60 * light), (int)(200 * light));
        });
        Assert.InRange(Compare(picture, ThereAndBack(picture, 128, 128, format), format).Quality, least, 99);
    }

    [Theory]
    [InlineData(BlockFormat.Bc1)]
    [InlineData(BlockFormat.Bc3)]
    [InlineData(BlockFormat.Etc2Rgb)]
    [InlineData(BlockFormat.Etc2Rgba)]
    public void Black_letters_on_white_stay_black_and_white(BlockFormat format)
    {
        var picture = Picture(64, 64, (x, y) => x * 3 / 7 % 2 == 0 && y / 5 % 2 == 0 ? (0, 0, 0, 255) : (255, 255, 255, 255));
        Assert.InRange(Compare(picture, ThereAndBack(picture, 64, 64, format), format).Quality, 30, 99);
    }

    [Theory]
    [InlineData(BlockFormat.Bc3)]
    [InlineData(BlockFormat.Etc2Rgba)]
    public void Holes_stay_holes(BlockFormat format)
    {
        var picture = Picture(32, 32, (x, y) => (90, 90, 90, (x / 3 + y / 3) % 2 * 255));
        var other = ThereAndBack(picture, 32, 32, format);
        for (var i = 3; i < picture.Length; i += 4) Assert.InRange(Math.Abs(picture[i] - other[i]), 0, 12);
    }

    [Fact]
    public void Any_block_can_be_read_again()
    {
        // Noise is the worst case. It must not become something else altogether, such as another mode of the format.
        var random = new Random(1);
        foreach (var format in Enum.GetValues<BlockFormat>())
            for (var spread = 16; spread <= 256; spread *= 2)
            {
                var from = 256 - spread;
                var picture = Picture(64, 64, (x, y) => (from + random.Next(spread), random.Next(spread), from / 2 + random.Next(spread), random.Next(spread)));
                var (_, quality) = Compare(picture, ThereAndBack(picture, 64, 64, format), format);
                // Noise that fills a range of n values is n / √12 away from its mean, which is what a block of a single colour would give.
                Assert.True(quality > 20 * Math.Log10(255 / (spread / Math.Sqrt(12))) - 0.5, $"{format}, {spread}: {quality:0.0} dB");
            }
    }

    [Fact]
    public void Edges_that_fill_no_block_repeat_the_last_pixels()
    {
        foreach (var format in Enum.GetValues<BlockFormat>())
            foreach (var (width, height) in new[] { (1, 1), (2, 1), (2, 2), (5, 7), (6, 4) })
            {
                var picture = Picture(width, height, (x, y) => (100 + x, 100 + x, 100 + x, 100 + x));
                Assert.InRange(Compare(picture, ThereAndBack(picture, width, height, format), format).Largest, 0, 6);
            }
    }

    [Fact]
    public void Pictures_without_alpha_need_no_fourth_byte()
    {
        var random = new Random(3);
        var four = Picture(13, 8, (_, _) => (random.Next(256), random.Next(256), random.Next(256), 255));
        var three = four.Where((_, i) => i % 4 != 3).ToArray();
        foreach (var format in Enum.GetValues<BlockFormat>())
            Assert.Equal(BlockCompression.Compress(four, 4, 13, 8, 1, format), BlockCompression.Compress(three, 3, 13, 8, 1, format));
    }

    [Fact]
    public void Smaller_versions_follow_the_picture()
    {
        // 12 x 8, 6 x 4, 3 x 2, 1 x 1, each in a grey of its own.
        (int Width, int Height)[] levels = [(12, 8), (6, 4), (3, 2), (1, 1)];
        var greys = levels.Select((l, i) => Picture(l.Width, l.Height, (_, _) => (50 * i, 50 * i, 50 * i, 255))).ToList();
        foreach (var format in Enum.GetValues<BlockFormat>())
        {
            var small = BlockCompression.Compress(greys.SelectMany(g => g).ToArray(), 4, 12, 8, 4, format);
            var from = 0;
            foreach (var (level, grey) in levels.Zip(greys))
            {
                var size = BlockCompression.SizeOf(level.Width, level.Height, format);
                Assert.InRange(Compare(grey, BlockDecoder.Decode(small[from..(from + size)], level.Width, level.Height, format), format).Largest, 0, 2);
                from += size;
            }
            Assert.Equal(small.Length, from);
        }
    }

    [Fact]
    public void Does_not_write_beyond_what_it_was_given()
    {
        Assert.Throws<ArgumentException>(() => BlockCompression.Compress(new byte[63], 4, 4, 4, BlockFormat.Bc1, new byte[8]));
        Assert.Throws<ArgumentException>(() => BlockCompression.Compress(new byte[64], 4, 4, 4, BlockFormat.Bc3, new byte[8]));
        Assert.Throws<ArgumentOutOfRangeException>(() => BlockCompression.Compress(new byte[64], 4, 0, 4, BlockFormat.Bc1, new byte[8]));
        Assert.Throws<ArgumentOutOfRangeException>(() => BlockCompression.Compress(new byte[64], 2, 4, 4, BlockFormat.Bc1, new byte[8]));
    }
}

/// <summary>
/// Reads the blocks as a graphics card does, written from the Khronos Data Format Specification and not from the compressor. The modes
/// "T" and "H" of ETC2 are missing on purpose: the compressor never uses them.
/// </summary>
internal static class BlockDecoder
{
    public static byte[] Decode(byte[] data, int width, int height, BlockFormat format)
    {
        var rgba = new byte[width * height * 4];
        var size = BlockCompression.BytesPerBlock(format);
        var across = (width + 3) / 4;
        for (var block = 0; block < data.Length / size; block++)
        {
            var bytes = data.AsSpan(block * size, size);
            var pixels = new int[16, 4];
            for (var i = 0; i < 16; i++) pixels[i, 3] = 255;
            switch (format)
            {
                case BlockFormat.Bc1: Bc1(bytes, pixels, false); break;
                case BlockFormat.Bc3: Bc1(bytes[8..], pixels, true); Bc4(bytes, pixels, 3); break;
                case BlockFormat.Bc5: Bc4(bytes, pixels, 0); Bc4(bytes[8..], pixels, 1); break;
                case BlockFormat.Etc2Rgb: Etc2(bytes, pixels); break;
                case BlockFormat.Etc2Rgba: Etc2(bytes[8..], pixels); Eac(bytes, pixels, 3, false); break;
                case BlockFormat.EacRg: Eac(bytes, pixels, 0, true); Eac(bytes[8..], pixels, 1, true); break;
            }
            for (var i = 0; i < 16; i++)
            {
                var (x, y) = (block % across * 4 + i % 4, block / across * 4 + i / 4);
                if (x >= width || y >= height) continue;
                for (var c = 0; c < 4; c++) rgba[(y * width + x) * 4 + c] = (byte)pixels[i, c];
            }
        }
        return rgba;
    }

    private static void Bc1(ReadOnlySpan<byte> b, int[,] pixels, bool alwaysFour)
    {
        int c0 = b[0] | b[1] << 8, c1 = b[2] | b[3] << 8;
        static int[] Wide(int c) => [(c >> 11) * 255 / 31, (c >> 5 & 63) * 255 / 63, (c & 31) * 255 / 31];
        var (a, z) = (Wide(c0), Wide(c1));
        for (var i = 0; i < 16; i++)
        {
            var index = b[4 + i / 4] >> (i % 4 * 2) & 3;
            for (var c = 0; c < 3; c++)
                pixels[i, c] = index switch
                {
                    0 => a[c],
                    1 => z[c],
                    2 when c0 > c1 || alwaysFour => (2 * a[c] + z[c]) / 3,
                    3 when c0 > c1 || alwaysFour => (a[c] + 2 * z[c]) / 3,
                    2 => (a[c] + z[c]) / 2,
                    _ => 0,
                };
            if (index == 3 && c0 <= c1 && !alwaysFour) pixels[i, 3] = 0;
        }
    }

    private static void Bc4(ReadOnlySpan<byte> b, int[,] pixels, int channel)
    {
        int a = b[0], z = b[1];
        var bits = BinaryPrimitives.ReadUInt64LittleEndian(b) >> 16;
        for (var i = 0; i < 16; i++)
        {
            var index = (int)(bits >> (3 * i) & 7);
            pixels[i, channel] = index switch
            {
                0 => a,
                1 => z,
                _ when a > z => ((8 - index) * a + (index - 1) * z) / 7,
                6 => 0,
                7 => 255,
                _ => ((6 - index) * a + (index - 1) * z) / 5,
            };
        }
    }

    private static readonly int[,] EtcSteps = { { 2, 8 }, { 5, 17 }, { 9, 29 }, { 13, 42 }, { 18, 60 }, { 24, 80 }, { 33, 106 }, { 47, 183 } };

    private static void Etc2(ReadOnlySpan<byte> b, int[,] pixels)
    {
        var bits = BinaryPrimitives.ReadUInt64BigEndian(b);
        int Get(int high, int low) => (int)(bits >> low & (1ul << (high - low + 1)) - 1);
        var colours = new int[2, 3];
        if (Get(33, 33) == 0)
            for (var c = 0; c < 3; c++) (colours[0, c], colours[1, c]) = (Get(63 - 8 * c, 60 - 8 * c) * 17, Get(59 - 8 * c, 56 - 8 * c) * 17);
        else
            for (var c = 0; c < 3; c++)
            {
                var first = Get(63 - 8 * c, 59 - 8 * c);
                var second = first + (Get(58 - 8 * c, 56 - 8 * c) ^ 4) - 4;
                if (second is < 0 or > 31)
                {
                    if (c < 2) throw new InvalidDataException("Mode T or H");
                    Plane(Get, pixels);
                    return;
                }
                (colours[0, c], colours[1, c]) = (first << 3 | first >> 2, second << 3 | second >> 2);
            }
        for (var i = 0; i < 16; i++)
        {
            var (x, y) = (i % 4, i / 4);
            var half = (Get(32, 32) == 1 ? y : x) / 2;
            var place = x * 4 + y;
            var step = EtcSteps[half == 0 ? Get(39, 37) : Get(36, 34), Get(place, place)] * (Get(place + 16, place + 16) == 1 ? -1 : 1);
            for (var c = 0; c < 3; c++) pixels[i, c] = Math.Clamp(colours[half, c] + step, 0, 255);
        }
    }

    private static void Plane(Func<int, int, int> get, int[,] pixels)
    {
        int[] bits = [6, 7, 6];
        int[] o = [get(62, 57), get(56, 56) << 6 | get(54, 49), get(48, 48) << 5 | get(44, 43) << 3 | get(41, 39)];
        int[] h = [get(38, 34) << 1 | get(32, 32), get(31, 25), get(24, 19)];
        int[] v = [get(18, 13), get(12, 6), get(5, 0)];
        for (var c = 0; c < 3; c++)
        {
            int Wide(int value) => value << (8 - bits[c]) | value >> (2 * bits[c] - 8);
            var (origin, across, down) = (Wide(o[c]), Wide(h[c]), Wide(v[c]));
            for (var i = 0; i < 16; i++) pixels[i, c] = Math.Clamp((i % 4 * (across - origin) + i / 4 * (down - origin) + 4 * origin + 2) >> 2, 0, 255);
        }
    }

    private static readonly int[][] EacSteps =
    [
        [-3, -6, -9, -15, 2, 5, 8, 14], [-3, -7, -10, -13, 2, 6, 9, 12], [-2, -5, -8, -13, 1, 4, 7, 12], [-2, -4, -6, -13, 1, 3, 5, 12],
        [-3, -6, -8, -12, 2, 5, 7, 11], [-3, -7, -9, -11, 2, 6, 8, 10], [-4, -7, -8, -11, 3, 6, 7, 10], [-3, -5, -8, -11, 2, 4, 7, 10],
        [-2, -6, -8, -10, 1, 5, 7, 9], [-2, -5, -8, -10, 1, 4, 7, 9], [-2, -4, -8, -10, 1, 3, 7, 9], [-2, -5, -7, -10, 1, 4, 6, 9],
        [-3, -4, -7, -10, 2, 3, 6, 9], [-1, -2, -3, -10, 0, 1, 2, 9], [-4, -6, -8, -9, 3, 5, 7, 8], [-3, -5, -7, -9, 2, 4, 6, 8],
    ];

    /// <param name="fine">11 bits, as for red and green, instead of the 8 of transparency.</param>
    private static void Eac(ReadOnlySpan<byte> b, int[,] pixels, int channel, bool fine)
    {
        var bits = BinaryPrimitives.ReadUInt64BigEndian(b);
        int middle = b[0], factor = b[1] >> 4;
        var steps = EacSteps[b[1] & 15];
        for (var i = 0; i < 16; i++)
        {
            var step = steps[bits >> (45 - 3 * (i % 4 * 4 + i / 4)) & 7];
            pixels[i, channel] = fine
                ? (int)Math.Round(Math.Clamp(middle * 8 + 4 + step * (factor == 0 ? 1 : factor * 8), 0, 2047) * 255 / 2047.0)
                : Math.Clamp(middle + step * factor, 0, 255);
        }
    }
}
