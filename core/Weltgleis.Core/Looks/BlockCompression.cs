using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Weltgleis.Core.Looks;

/// <summary>How a graphics card stores a texture in blocks of 4 x 4 pixels.</summary>
public enum BlockFormat
{
    /// <summary>BC1 (DXT1): colours without transparency on desktops, 8 bytes for a block.</summary>
    Bc1,
    /// <summary>BC3 (DXT5): colours with transparency on desktops, 16 bytes.</summary>
    Bc3,
    /// <summary>BC5 (RGTC): red and green on desktops, for normals, 16 bytes.</summary>
    Bc5,
    /// <summary>ETC2: colours without transparency on tablets and phones, 8 bytes.</summary>
    Etc2Rgb,
    /// <summary>ETC2 with EAC: colours with transparency on tablets and phones, 16 bytes.</summary>
    Etc2Rgba,
    /// <summary>EAC: red and green on tablets and phones, for normals, 16 bytes.</summary>
    EacRg,
}

/// <summary>
/// Makes textures small for the memory of the graphics card: an eighth or a quarter of four bytes for each pixel. Downloaded
/// vehicles need this while the game runs, and the export templates of Godot come without a compressor.
/// The formats are described in the Khronos Data Format Specification 1.4, chapters 18 (BC1, BC3), 19 (BC5), 21 (ETC1), 22 (ETC2)
/// and 23 (EAC): https://registry.khronos.org/DataFormat/specs/1.4/dataformat.1.4.html
/// </summary>
public static class BlockCompression
{
    private const int Side = 4, Pixels = Side * Side;

    // Otherwise the first textures would be done with slow code, before .NET has noticed that it is worth making it fast.
    private const MethodImplOptions AtOnce = MethodImplOptions.AggressiveOptimization;

    public static int BytesPerBlock(BlockFormat format) => format is BlockFormat.Bc1 or BlockFormat.Etc2Rgb ? 8 : 16;

    /// <summary>The size of a compressed picture in bytes. Blocks at the edge are always whole.</summary>
    public static int SizeOf(int width, int height, BlockFormat format) => (width + 3) / Side * ((height + 3) / Side) * BytesPerBlock(format);

    /// <summary>Compresses a picture and its smaller versions for the distance, which follow each other without a gap, each half as large as
    /// the one before and at least one pixel wide and high.</summary>
    /// <param name="pixels">Red, green, blue and perhaps alpha, one byte each.</param>
    /// <param name="channels">3 without alpha, 4 with it.</param>
    /// <param name="levels">How many there are, with the full size.</param>
    public static byte[] Compress(ReadOnlyMemory<byte> pixels, int channels, int width, int height, int levels, BlockFormat format)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(levels);
        (int Width, int Height) Level(int i) => (Math.Max(width >> i, 1), Math.Max(height >> i, 1));
        var target = new byte[Enumerable.Range(0, levels).Select(Level).Sum(l => SizeOf(l.Width, l.Height, format))];
        var (from, to) = (0, 0);
        for (var i = 0; i < levels; i++)
        {
            var (w, h) = Level(i);
            Compress(pixels[from..], channels, w, h, format, target.AsMemory(to));
            from += w * h * channels;
            to += SizeOf(w, h, format);
        }
        return target;
    }

    /// <summary>Compresses a picture on all processors.</summary>
    /// <param name="pixels">Row by row: red, green, blue and perhaps alpha, one byte each.</param>
    /// <param name="channels">3 without alpha, 4 with it.</param>
    /// <param name="target">Receives <see cref="SizeOf"/> bytes.</param>
    public static void Compress(ReadOnlyMemory<byte> pixels, int channels, int width, int height, BlockFormat format, Memory<byte> target)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (channels is not (3 or 4)) throw new ArgumentOutOfRangeException(nameof(channels));
        if (pixels.Length < width * height * channels) throw new ArgumentException("There are not enough pixels.", nameof(pixels));
        if (target.Length < SizeOf(width, height, format)) throw new ArgumentException("There is not enough room.", nameof(target));
        var row = SizeOf(width, 1, format);
        Parallel.For(0, (height + 3) / Side, y => CompressRow(pixels.Span, channels, width, height, y * Side, format, target.Span.Slice(y * row, row)));
    }

    [MethodImpl(AtOnce)]
    private static void CompressRow(ReadOnlySpan<byte> picture, int channels, int width, int height, int top, BlockFormat format, Span<byte> target)
    {
        Span<uint> block = stackalloc uint[Pixels];
        var pixels = MemoryMarshal.Cast<uint, byte>(block);
        var size = BytesPerBlock(format);
        // Neighbouring blocks are often the same, above all where a vehicle has one colour.
        Span<uint> before = stackalloc uint[Pixels];
        for (var left = 0; left < width; left += Side)
        {
            Read(picture, channels, width, height, left, top, block);
            var place = target.Slice(left / Side * size, size);
            if (left > 0 && block.SequenceEqual(before))
            {
                target.Slice((left / Side - 1) * size, size).CopyTo(place);
                continue;
            }
            block.CopyTo(before);
            switch (format)
            {
                case BlockFormat.Bc1:
                    Bc.Colours(pixels, place);
                    break;
                case BlockFormat.Bc3:
                    Bc.Channel(pixels, 3, place);
                    Bc.Colours(pixels, place[8..]);
                    break;
                case BlockFormat.Bc5:
                    Bc.Channel(pixels, 0, place);
                    Bc.Channel(pixels, 1, place[8..]);
                    break;
                case BlockFormat.Etc2Rgb:
                    Etc.Colours(pixels, place);
                    break;
                case BlockFormat.Etc2Rgba:
                    Etc.Channel(pixels, 3, place);
                    Etc.Colours(pixels, place[8..]);
                    break;
                default:
                    Etc.Channel(pixels, 0, place);
                    Etc.Channel(pixels, 1, place[8..]);
                    break;
            }
        }
    }

    /// <summary>One block. Beyond the edge the last pixels are repeated.</summary>
    [MethodImpl(AtOnce)]
    private static void Read(ReadOnlySpan<byte> picture, int channels, int width, int height, int left, int top, Span<uint> block)
    {
        for (var y = 0; y < Side; y++)
        {
            var row = picture.Slice(Math.Min(top + y, height - 1) * width * channels, width * channels);
            if (channels == 4 && left + Side <= width) MemoryMarshal.Cast<byte, uint>(row.Slice(left * 4, Side * 4)).CopyTo(block[(y * Side)..]);
            else
                for (var x = 0; x < Side; x++)
                {
                    var pixel = row.Slice(Math.Min(left + x, width - 1) * channels, channels);
                    block[y * Side + x] = pixel[0] | (uint)pixel[1] << 8 | (uint)pixel[2] << 16 | (channels == 4 ? (uint)pixel[3] : 255) << 24;
                }
        }
    }

    private static int Square(int x) => x * x;

    /// <summary>The formats of desktops.</summary>
    private static class Bc
    {
        // For every value of 8 bits the two ends of 5 or 6 bits whose mixture 2 : 1 comes closest to it.
        private static readonly (byte From, byte To)[] Single5 = Singles(5), Single6 = Singles(6);

        private const int Calm = 12; // of 255

        private static (byte, byte)[] Singles(int bits)
        {
            var ends = 1 << bits;
            var best = new (byte, byte)[256];
            for (var value = 0; value < 256; value++)
            {
                var least = int.MaxValue;
                for (var a = 0; a < ends; a++)
                    for (var b = 0; b < ends; b++)
                    {
                        var (from, to) = (Wide(a, bits), Wide(b, bits));
                        // Cards round differently, so ends that lie close to each other are better.
                        var error = Math.Abs((2 * from + to) / 3 - value) * 100 + Math.Abs(from - to);
                        if (error < least) (least, best[value]) = (error, ((byte)a, (byte)b));
                    }
            }
            return best;
        }

        private static int Wide(int value, int bits) => value << (8 - bits) | value >> (2 * bits - 8);

        private static int Pack(int r, int g, int b) => r << 11 | g << 5 | b;

        private static int Quantize(float r, float g, float b) =>
            Pack((int)(Math.Clamp(r, 0, 255) * 31 / 255 + 0.5f), (int)(Math.Clamp(g, 0, 255) * 63 / 255 + 0.5f), (int)(Math.Clamp(b, 0, 255) * 31 / 255 + 0.5f));

        /// <summary>Two colours of 16 bits and for each pixel which mixture of them it is.</summary>
        [MethodImpl(AtOnce)]
        public static void Colours(ReadOnlySpan<byte> pixels, Span<byte> target)
        {
            int minR = 255, minG = 255, minB = 255, maxR = 0, maxG = 0, maxB = 0, sumR = 0, sumG = 0, sumB = 0;
            for (var i = 0; i < Pixels * 4; i += 4)
            {
                int r = pixels[i], g = pixels[i + 1], b = pixels[i + 2];
                (minR, maxR, sumR) = (Math.Min(minR, r), Math.Max(maxR, r), sumR + r);
                (minG, maxG, sumG) = (Math.Min(minG, g), Math.Max(maxG, g), sumG + g);
                (minB, maxB, sumB) = (Math.Min(minB, b), Math.Max(maxB, b), sumB + b);
            }
            if (minR == maxR && minG == maxG && minB == maxB)
            {
                var (r, g, b) = (Single5[minR], Single6[minG], Single5[minB]);
                // Every pixel is the mixture number 2.
                Write(target, Pack(r.From, g.From, b.From), Pack(r.To, g.To, b.To), 0xAAAAAAAA);
                return;
            }

            // The line through the colours along which they differ most.
            float meanR = sumR / (float)Pixels, meanG = sumG / (float)Pixels, meanB = sumB / (float)Pixels;
            float rr = 0, rg = 0, rb = 0, gg = 0, gb = 0, bb = 0;
            for (var i = 0; i < Pixels * 4; i += 4)
            {
                float r = pixels[i] - meanR, g = pixels[i + 1] - meanG, b = pixels[i + 2] - meanB;
                rr += r * r;
                rg += r * g;
                rb += r * b;
                gg += g * g;
                gb += g * b;
                bb += b * b;
            }
            var (x, y, z) = rr >= gg && rr >= bb ? (rr, rg, rb) : gg >= bb ? (rg, gg, gb) : (rb, gb, bb);
            for (var step = 0; step < 4; step++)
            {
                (x, y, z) = (x * rr + y * rg + z * rb, x * rg + y * gg + z * gb, x * rb + y * gb + z * bb);
                var largest = Math.Max(Math.Abs(x), Math.Max(Math.Abs(y), Math.Abs(z)));
                if (largest < 1e-6f) break;
                (x, y, z) = (x / largest, y / largest, z / largest);
            }
            int first = 0, last = 0;
            float low = float.MaxValue, high = float.MinValue;
            for (var i = 0; i < Pixels * 4; i += 4)
            {
                var along = pixels[i] * x + pixels[i + 1] * y + pixels[i + 2] * z;
                if (along < low) (low, first) = (along, i);
                if (along > high) (high, last) = (along, i);
            }
            var from = Quantize(pixels[last], pixels[last + 1], pixels[last + 2]);
            var to = Quantize(pixels[first], pixels[first + 1], pixels[first + 2]);
            var indices = Match(pixels, from, to, out var error);
            // Better ends for these mixtures, as long as there are any.
            for (var step = 0; step < 2 && error > 0; step++)
            {
                if (!Refine(pixels, indices, out var betterFrom, out var betterTo) || (betterFrom == from && betterTo == to)) break;
                var better = Match(pixels, betterFrom, betterTo, out var newError);
                if (newError >= error) break;
                (from, to, indices, error) = (betterFrom, betterTo, better, newError);
            }
            // Where there is only a little noise, the steps between the ends are coarser than the noise itself.
            if (maxR - minR <= Calm && maxG - minG <= Calm && maxB - minB <= Calm)
            {
                var (r, g, b) = (Single5[(sumR + 8) / Pixels], Single6[(sumG + 8) / Pixels], Single5[(sumB + 8) / Pixels]);
                var (evenFrom, evenTo) = (Pack(r.From, g.From, b.From), Pack(r.To, g.To, b.To));
                var even = Match(pixels, evenFrom, evenTo, out var newError);
                if (newError < error) (from, to, indices) = (evenFrom, evenTo, even);
            }
            Write(target, from, to, indices);
        }

        /// <summary>The larger number comes first, which means four colours instead of three and a hole.</summary>
        private static void Write(Span<byte> target, int from, int to, uint indices)
        {
            if (from < to) (from, to, indices) = (to, from, indices ^ 0x55555555);
            else if (from == to) indices = 0;
            BinaryPrimitives.WriteUInt16LittleEndian(target, (ushort)from);
            BinaryPrimitives.WriteUInt16LittleEndian(target[2..], (ushort)to);
            BinaryPrimitives.WriteUInt32LittleEndian(target[4..], indices);
        }

        [MethodImpl(AtOnce)]
        private static uint Match(ReadOnlySpan<byte> pixels, int from, int to, out int error)
        {
            int r0 = Wide(from >> 11, 5), g0 = Wide(from >> 5 & 63, 6), b0 = Wide(from & 31, 5);
            int r1 = Wide(to >> 11, 5), g1 = Wide(to >> 5 & 63, 6), b1 = Wide(to & 31, 5);
            int r2 = (2 * r0 + r1) / 3, g2 = (2 * g0 + g1) / 3, b2 = (2 * b0 + b1) / 3;
            int r3 = (r0 + 2 * r1) / 3, g3 = (g0 + 2 * g1) / 3, b3 = (b0 + 2 * b1) / 3;
            var indices = 0u;
            error = 0;
            for (var i = 0; i < Pixels; i++)
            {
                int r = pixels[i * 4], g = pixels[i * 4 + 1], b = pixels[i * 4 + 2];
                var least = (Square(r - r0) + Square(g - g0) + Square(b - b0)) << 2;
                // The number is in the lowest bits, so that no branch is needed.
                least = Math.Min(least, (Square(r - r1) + Square(g - g1) + Square(b - b1)) << 2 | 1);
                least = Math.Min(least, (Square(r - r2) + Square(g - g2) + Square(b - b2)) << 2 | 2);
                least = Math.Min(least, (Square(r - r3) + Square(g - g3) + Square(b - b3)) << 2 | 3);
                error += least >> 2;
                indices |= (uint)(least & 3) << (2 * i);
            }
            return indices;
        }

        /// <summary>The ends with the smallest sum of squared errors, if every pixel keeps its mixture.</summary>
        [MethodImpl(AtOnce)]
        private static bool Refine(ReadOnlySpan<byte> pixels, uint indices, out int from, out int to)
        {
            (from, to) = (0, 0);
            // Thirds of the first end in the mixtures 0 to 3.
            ReadOnlySpan<int> thirds = [3, 0, 2, 1];
            int aa = 0, ab = 0, bb = 0, ar = 0, ag = 0, abl = 0, sumR = 0, sumG = 0, sumB = 0;
            for (var i = 0; i < Pixels; i++)
            {
                var a = thirds[(int)(indices >> (2 * i) & 3)];
                int r = pixels[i * 4], g = pixels[i * 4 + 1], b = pixels[i * 4 + 2];
                aa += a * a;
                ab += a * (3 - a);
                bb += (3 - a) * (3 - a);
                ar += a * r;
                ag += a * g;
                abl += a * b;
                sumR += r;
                sumG += g;
                sumB += b;
            }
            var determinant = aa * bb - ab * ab;
            if (determinant == 0) return false;
            var f = 3f / determinant;
            int br = 3 * sumR - ar, bg = 3 * sumG - ag, bbl = 3 * sumB - abl;
            from = Quantize((ar * bb - br * ab) * f, (ag * bb - bg * ab) * f, (abl * bb - bbl * ab) * f);
            to = Quantize((br * aa - ar * ab) * f, (bg * aa - ag * ab) * f, (bbl * aa - abl * ab) * f);
            return true;
        }

        // Of the steps from the smallest value to the largest one.
        private static ReadOnlySpan<byte> Numbers => [1, 7, 6, 5, 4, 3, 2, 0];

        /// <summary>A single channel (BC4): the largest and the smallest value, and six between them.</summary>
        [MethodImpl(AtOnce)]
        public static void Channel(ReadOnlySpan<byte> pixels, int channel, Span<byte> target)
        {
            int min = 255, max = 0;
            for (var i = channel; i < Pixels * 4; i += 4) (min, max) = (Math.Min(min, pixels[i]), Math.Max(max, pixels[i]));
            var bits = 0ul;
            if (max > min)
            {
                var scale = 7f / (max - min);
                for (var i = 0; i < Pixels; i++)
                {
                    var step = (int)((pixels[i * 4 + channel] - min) * scale + 0.5f);
                    bits |= (ulong)Numbers[step] << (3 * i);
                }
            }
            BinaryPrimitives.WriteUInt64LittleEndian(target, bits << 16 | (uint)min << 8 | (uint)max);
        }
    }

    /// <summary>The formats of tablets and phones. Their pixels are counted column by column, and their bytes begin with the highest.</summary>
    private static class Etc
    {
        // How much brighter or darker a pixel can be than the colour of its half.
        private static readonly int[] Small = [2, 5, 9, 13, 18, 24, 33, 47], Large = [8, 17, 29, 42, 60, 80, 106, 183];

        // The pixels of the halves: left, right, upper, lower.
        private static ReadOnlySpan<byte> Places => [0, 1, 4, 5, 8, 9, 12, 13, 2, 3, 6, 7, 10, 11, 14, 15, 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15];

        private static int Wide4(int value) => value * 17;
        private static int Wide5(int value) => value << 3 | value >> 2;
        private static int Wide6(int value) => value << 2 | value >> 4;
        private static int Wide7(int value) => value << 1 | value >> 6;
        private static int Narrow(float value, int most) => (int)(Math.Clamp(value, 0, 255) * most / 255 + 0.5f);

        // Squared error of a whole block: 12 of 255 for each channel of each pixel.
        private const int Rough = Pixels * 3 * 12 * 12;

        [MethodImpl(AtOnce)]
        public static void Colours(ReadOnlySpan<byte> pixels, Span<byte> target)
        {
            var best = Plane(pixels, out var error);
            for (var flip = 0; flip < 2 && error > 0; flip++)
            {
                var halves = Halves(pixels, flip == 1, false, out var other);
                if (other < error) (best, error) = (halves, other);
            }
            // Letters and edges: the middle between light and dark reaches both, the mean may not.
            for (var flip = 0; flip < 2 && error > Rough; flip++)
            {
                var halves = Halves(pixels, flip == 1, true, out var other);
                if (other < error) (best, error) = (halves, other);
            }
            BinaryPrimitives.WriteUInt64BigEndian(target, best);
        }

        /// <summary>Two halves, each with one colour, and for each pixel how bright it is: what ETC1 can do.</summary>
        /// <param name="flip">The halves lie above each other instead of side by side.</param>
        /// <param name="middle">Start from the middle between light and dark instead of the mean.</param>
        [MethodImpl(AtOnce)]
        private static ulong Halves(ReadOnlySpan<byte> pixels, bool flip, bool middle, out int error)
        {
            Span<int> sums = stackalloc int[6], darkest = stackalloc int[6], lightest = stackalloc int[6];
            sums.Clear();
            darkest.Fill(255);
            lightest.Clear();
            for (var i = 0; i < Pixels; i++)
            {
                var half = i / 8 * 3;
                var pixel = pixels.Slice(Places[(flip ? Pixels : 0) + i] * 4, 4);
                for (var c = 0; c < 3; c++)
                {
                    int value = pixel[c];
                    sums[half + c] += value;
                    darkest[half + c] = Math.Min(darkest[half + c], value);
                    lightest[half + c] = Math.Max(lightest[half + c], value);
                }
            }
            Span<float> starts = stackalloc float[6];
            for (var i = 0; i < 6; i++) starts[i] = middle ? (darkest[i] + lightest[i]) / 2f : sums[i] / 8f;
            Span<int> codes = stackalloc int[6], colours = stackalloc int[6];
            var close = true;
            for (var c = 0; c < 3; c++)
            {
                (codes[c], codes[c + 3]) = (Narrow(starts[c], 31), Narrow(starts[c + 3], 31));
                close &= codes[c + 3] - codes[c] is >= -4 and <= 3;
            }
            var bits = flip ? 1ul << 32 : 0;
            if (close) bits |= 1ul << 33;
            for (var c = 0; c < 3; c++)
            {
                var shift = 56 - 8 * c;
                if (close)
                {
                    bits |= (ulong)(uint)(codes[c] << 3 | codes[c + 3] - codes[c] & 7) << shift;
                    (colours[c], colours[c + 3]) = (Wide5(codes[c]), Wide5(codes[c + 3]));
                }
                else
                {
                    (codes[c], codes[c + 3]) = (Narrow(starts[c], 15), Narrow(starts[c + 3], 15));
                    bits |= (ulong)(uint)(codes[c] << 4 | codes[c + 3]) << shift;
                    (colours[c], colours[c + 3]) = (Wide4(codes[c]), Wide4(codes[c + 3]));
                }
            }
            error = 0;
            Span<int> reds = stackalloc int[8], greens = stackalloc int[8], blues = stackalloc int[8];
            for (var half = 0; half < 2; half++)
            {
                int r = colours[half * 3], g = colours[half * 3 + 1], b = colours[half * 3 + 2];
                var places = Places.Slice(((flip ? 2 : 0) + half) * 8, 8);
                for (var i = 0; i < 8; i++)
                {
                    var pixel = pixels.Slice(places[i] * 4, 4);
                    (reds[i], greens[i], blues[i]) = (pixel[0], pixel[1], pixel[2]);
                }
                // Four pixels at a time.
                var (red0, green0, blue0) = (Vector128.Create<int>(reds), Vector128.Create<int>(greens), Vector128.Create<int>(blues));
                var (red1, green1, blue1) = (Vector128.Create<int>(reds[4..]), Vector128.Create<int>(greens[4..]), Vector128.Create<int>(blues[4..]));
                var middleSum = Vector128.Create(r + g + b);
                var darker0 = Vector128.LessThan(red0 + green0 + blue0, middleSum);
                var darker1 = Vector128.LessThan(red1 + green1 + blue1, middleSum);
                var (table, least, large0, large1) = (0, int.MaxValue, Vector128<int>.Zero, Vector128<int>.Zero);
                for (var t = 0; t < 8; t++)
                {
                    // The number of the step is in the lowest bit.
                    var best0 = Vector128.Min(Errors(red0, green0, blue0, darker0, r, g, b, Small[t]) << 1, Errors(red0, green0, blue0, darker0, r, g, b, Large[t]) << 1 | Vector128<int>.One);
                    var best1 = Vector128.Min(Errors(red1, green1, blue1, darker1, r, g, b, Small[t]) << 1, Errors(red1, green1, blue1, darker1, r, g, b, Large[t]) << 1 | Vector128<int>.One);
                    var sum = Vector128.Sum((best0 >> 1) + (best1 >> 1));
                    if (sum < least) (table, least, large0, large1) = (t, sum, best0, best1);
                }
                error += least;
                bits |= (ulong)table << (half == 0 ? 37 : 34);
                var large = (large0 << 31).ExtractMostSignificantBits() | (large1 << 31).ExtractMostSignificantBits() << 4;
                var dark = darker0.ExtractMostSignificantBits() | darker1.ExtractMostSignificantBits() << 4;
                for (var i = 0; i < 8; i++)
                {
                    var place = places[i] % Side * Side + places[i] / Side;
                    bits |= (ulong)(large >> i & 1) << place | (ulong)(dark >> i & 1) << (place + 16);
                }
            }
            return bits;
        }

        /// <summary>The squared errors of four pixels that are a step brighter or darker than a colour.</summary>
        private static Vector128<int> Errors(Vector128<int> red, Vector128<int> green, Vector128<int> blue, Vector128<int> darker, int r, int g, int b, int step)
        {
            var dr = red - Vector128.ConditionalSelect(darker, Vector128.Create(Math.Max(r - step, 0)), Vector128.Create(Math.Min(r + step, 255)));
            var dg = green - Vector128.ConditionalSelect(darker, Vector128.Create(Math.Max(g - step, 0)), Vector128.Create(Math.Min(g + step, 255)));
            var db = blue - Vector128.ConditionalSelect(darker, Vector128.Create(Math.Max(b - step, 0)), Vector128.Create(Math.Min(b + step, 255)));
            return dr * dr + dg * dg + db * db;
        }

        /// <summary>
        /// A smooth change of colour from corner to corner. Also by far the best for a single colour, because it has 6 or 7 bits
        /// for each channel.
        /// </summary>
        [MethodImpl(AtOnce)]
        private static ulong Plane(ReadOnlySpan<byte> pixels, out int error)
        {
            Span<int> o = stackalloc int[3], h = stackalloc int[3], v = stackalloc int[3];
            Span<int> wideO = stackalloc int[3], wideH = stackalloc int[3], wideV = stackalloc int[3];
            for (var c = 0; c < 3; c++)
            {
                int sum = 0, across = 0, down = 0;
                for (var i = 0; i < Pixels; i++)
                {
                    var value = pixels[i * 4 + c];
                    sum += value;
                    across += value * (2 * (i % Side) - 3);
                    down += value * (2 * (i / Side) - 3);
                }
                // The plane with the smallest squared error. 80 is the sum of (2 x - 3)² over the block.
                float mean = sum / 16f, slopeX = across / 40f, slopeY = down / 40f, origin = mean - 1.5f * (slopeX + slopeY);
                var most = c == 1 ? 127 : 63;
                (o[c], h[c], v[c]) = (Narrow(origin, most), Narrow(origin + 4 * slopeX, most), Narrow(origin + 4 * slopeY, most));
                (wideO[c], wideH[c], wideV[c]) = c == 1 ? (Wide7(o[c]), Wide7(h[c]), Wide7(v[c])) : (Wide6(o[c]), Wide6(h[c]), Wide6(v[c]));
            }
            error = 0;
            for (var i = 0; i < Pixels; i++)
                for (var c = 0; c < 3; c++)
                    error += Square(pixels[i * 4 + c] - Math.Clamp((i % Side * (wideH[c] - wideO[c]) + i / Side * (wideV[c] - wideO[c]) + 4 * wideO[c] + 2) >> 2, 0, 255));

            var upper = o[0] << 25 | o[1] >> 6 << 24 | (o[1] & 63) << 17 | o[2] >> 5 << 16 | (o[2] >> 3 & 3) << 11 | (o[2] & 7) << 7 | h[0] >> 1 << 2 | 2 | h[0] & 1;
            var lower = (uint)h[1] << 25 | (uint)(h[2] << 19 | v[0] << 13 | v[1] << 6 | v[2]);
            var bits = (ulong)(uint)upper << 32 | lower;
            // A block is a plane if, read as two halves, the blue of the second one is out of range while red and green are not. The
            // bits that are left over see to that.
            if ((bits >> 58 & 1) != 0) bits |= 1ul << 63;
            if ((bits >> 50 & 1) != 0) bits |= 1ul << 55;
            if ((bits >> 43 & 3) + (bits >> 40 & 3) >= 4) bits |= 7ul << 45;
            else bits |= 1ul << 42;
            return bits;
        }

        // Steps of EAC, table by table. The second four of each are the first four turned round: -1 - step.
        private static readonly int[] Steps =
        [
            -3, -6, -9, -15, 2, 5, 8, 14, -3, -7, -10, -13, 2, 6, 9, 12, -2, -5, -8, -13, 1, 4, 7, 12, -2, -4, -6, -13, 1, 3, 5, 12,
            -3, -6, -8, -12, 2, 5, 7, 11, -3, -7, -9, -11, 2, 6, 8, 10, -4, -7, -8, -11, 3, 6, 7, 10, -3, -5, -8, -11, 2, 4, 7, 10,
            -2, -6, -8, -10, 1, 5, 7, 9, -2, -5, -8, -10, 1, 4, 7, 9, -2, -4, -8, -10, 1, 3, 7, 9, -2, -5, -7, -10, 1, 4, 6, 9,
            -3, -4, -7, -10, 2, 3, 6, 9, -1, -2, -3, -10, 0, 1, 2, 9, -4, -6, -8, -9, 3, 5, 7, 8, -3, -5, -7, -9, 2, 4, 6, 8,
        ];
        private const int WithZero = 13; // the only table with the step 0

        /// <summary>A single channel: a middle, a factor, and for each pixel one of the eight steps of a table.</summary>
        [MethodImpl(AtOnce)]
        public static void Channel(ReadOnlySpan<byte> pixels, int channel, Span<byte> target)
        {
            int min = 255, max = 0;
            Span<short> values = stackalloc short[Pixels];
            for (var i = 0; i < Pixels; i++)
            {
                values[i] = pixels[i * 4 + channel];
                (min, max) = (Math.Min(min, values[i]), Math.Max(max, values[i]));
            }
            var (values0, values1) = (Vector128.Create<short>(values), Vector128.Create<short>(values[8..]));
            var (bestTable, bestFactor, bestMiddle, least) = (WithZero, 1, min, max == min ? 0 : int.MaxValue);
            for (var table = 0; table < 16 && least > 0; table++)
            {
                var steps = Steps.AsSpan(table * 8, 8);
                var width = steps[7] - steps[3];
                var factor = Math.Clamp((max - min + width / 2) / width, 1, 15);
                // The steps reach one further down than up.
                var middle = Math.Clamp((max + min + factor + 1) / 2, 0, 255);
                Vector128<short> nearest0 = Vector128<short>.AllBitsSet >>> 1, nearest1 = nearest0;
                foreach (var step in steps)
                {
                    var value = Vector128.Create((short)Math.Clamp(middle + step * factor, 0, 255));
                    nearest0 = Vector128.Min(nearest0, Vector128.Abs(values0 - value));
                    nearest1 = Vector128.Min(nearest1, Vector128.Abs(values1 - value));
                }
                // Below 256, so the squares fit into 16 bits without a sign.
                var (squares0, squares1) = ((nearest0 * nearest0).AsUInt16(), (nearest1 * nearest1).AsUInt16());
                var error = (int)Vector128.Sum(Vector128.WidenLower(squares0) + Vector128.WidenUpper(squares0) + Vector128.WidenLower(squares1) + Vector128.WidenUpper(squares1));
                if (error < least) (bestTable, bestFactor, bestMiddle, least) = (table, factor, middle, error);
            }
            var bits = (ulong)(uint)(bestMiddle << 8 | bestFactor << 4 | bestTable) << 48;
            var chosen = Steps.AsSpan(bestTable * 8, 8);
            for (var i = 0; i < Pixels; i++)
                bits |= (ulong)(Nearest(chosen, bestFactor, bestMiddle, pixels[i * 4 + channel]) & 7) << (45 - 3 * (i % Side * Side + i / Side));
            BinaryPrimitives.WriteUInt64BigEndian(target, bits);
        }

        /// <summary>The squared error of the best step, and in the lowest three bits which one it is.</summary>
        private static int Nearest(ReadOnlySpan<int> steps, int factor, int middle, int value)
        {
            var least = int.MaxValue;
            for (var i = 0; i < 8; i++) least = Math.Min(least, Square(Math.Clamp(middle + steps[i] * factor, 0, 255) - value) << 3 | i);
            return least;
        }
    }
}
