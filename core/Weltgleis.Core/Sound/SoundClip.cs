using System.Buffers.Binary;

namespace Weltgleis.Core.Sound;

/// <summary>A recording in memory: samples of 16 bits, one channel or two.</summary>
public sealed class SoundClip
{
    public SoundClip(int rate, short[] left, short[]? right = null)
    {
        if (rate < 1000 || right is not null && right.Length != left.Length) throw new ArgumentException("That is not a recording.");
        (Rate, Left, Right) = (rate, left, right);
    }

    /// <summary>Samples per second.</summary>
    public int Rate { get; }
    public short[] Left { get; }
    /// <summary>Null if the recording has one channel.</summary>
    public short[]? Right { get; }
    public double Seconds => (double)Left.Length / Rate;

    /// <summary>Cuts it into pieces of the same length. What is left over at the end is dropped.</summary>
    public IEnumerable<SoundClip> Split(double seconds)
    {
        var length = (int)Math.Round(seconds * Rate);
        for (var at = 0; at + length <= Left.Length; at += length) yield return new(Rate, Left[at..(at + length)], Right?[at..(at + length)]);
    }

    /// <summary>Reads a WAV file with 16 bits per sample.</summary>
    public static SoundClip FromWav(ReadOnlySpan<byte> file)
    {
        if (file.Length < 12 || !file[..4].SequenceEqual("RIFF"u8) || !file.Slice(8, 4).SequenceEqual("WAVE"u8)) throw new InvalidDataException("That is not a WAV file.");
        var (channels, rate) = (0, 0);
        for (var at = 12; at + 8 <= file.Length;)
        {
            var size = BinaryPrimitives.ReadUInt32LittleEndian(file[(at + 4)..]);
            var name = file.Slice(at, 4);
            var body = file[(at + 8)..];
            // Programs that write into a pipe do not know the length and put a very large number there.
            if (size < body.Length) body = body[..(int)size];
            if (name.SequenceEqual("fmt "u8) && body.Length >= 16)
            {
                // 1 is plain samples, 0xFFFE the same with more words about it.
                var kind = BinaryPrimitives.ReadUInt16LittleEndian(body);
                (channels, rate) = (BinaryPrimitives.ReadUInt16LittleEndian(body[2..]), (int)BinaryPrimitives.ReadUInt32LittleEndian(body[4..]));
                if (kind is not (1 or 0xFFFE) || BinaryPrimitives.ReadUInt16LittleEndian(body[14..]) != 16 || channels is not (1 or 2) || rate is < 8000 or > 192000)
                    throw new InvalidDataException("Only WAV files with 16 bits and one or two channels can be read.");
            }
            else if (name.SequenceEqual("data"u8) && channels > 0) return FromSamples(body, channels, rate);
            at += 8 + (int)Math.Min(size + (size & 1), int.MaxValue / 2);
        }
        throw new InvalidDataException("The WAV file has no sound in it.");
    }

    /// <param name="samples">16 bits each, the channels taking turns.</param>
    public static SoundClip FromSamples(ReadOnlySpan<byte> samples, int channels, int rate)
    {
        var count = samples.Length / 2 / channels;
        var all = new short[channels][];
        for (var c = 0; c < channels; c++)
        {
            all[c] = new short[count];
            for (var i = 0; i < count; i++) all[c][i] = BinaryPrimitives.ReadInt16LittleEndian(samples[((i * channels + c) * 2)..]);
        }
        return new SoundClip(rate, all[0], channels > 1 ? all[1] : null);
    }
}
