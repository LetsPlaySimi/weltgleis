using Weltgleis.Core.Sound;

namespace Weltgleis.Core.Tests.Sound;

public class RunPlayerTests
{
    private const int Rate = 48000;

    /// <summary>Stands in for a motor that speeds up: a tone with two harmonics that rises from 200 to 500 Hz in 30 s.</summary>
    private static Run Rising()
    {
        var samples = new short[30 * Rate];
        var phase = 0.0;
        for (var i = 0; i < samples.Length; i++)
        {
            phase += 2 * Math.PI * (200 + 10.0 * i / Rate) / Rate;
            samples[i] = (short)(8000 * (Math.Sin(phase) + 0.5 * Math.Sin(2 * phase + 1) + 0.3 * Math.Sin(5 * phase)));
        }
        var track = new SoundTrack(0.05, [.. Enumerable.Range(0, 601).Select(i => 200 + 0.5 * i)]);
        return new(new SoundRun { File = "a.wav", Track = track, Use = [[0.5, 29.5]] }, new(Rate, samples));
    }

    private static float[] Play(Run run, Func<double, double> pitch, double seconds, int seed, List<double>? begins = null)
    {
        var player = new RunPlayer(run, Rate, seed);
        var scratch = new Scratch(Rate);
        var sound = new float[(int)(seconds * Rate)];
        var pieces = 0;
        for (var i = 0; i < sound.Length; i += 256)
        {
            player.Add(sound.AsSpan(i, Math.Min(256, sound.Length - i)), default, pitch((double)i / Rate), 1, 1, scratch);
            if (player.Pieces == pieces) continue;
            pieces = player.Pieces;
            begins?.Add(player.Second);
        }
        return sound;
    }

    /// <summary>How strong a frequency is, as its share of the amplitude of the recording.</summary>
    private static double Strength(ReadOnlySpan<float> sound, double hertz)
    {
        var (c, s) = (0.0, 0.0);
        for (var i = 0; i < sound.Length; i++)
        {
            var window = 1 - Math.Cos(2 * Math.PI * i / sound.Length);
            c += sound[i] * window * Math.Cos(2 * Math.PI * hertz * i / Rate);
            s += sound[i] * window * Math.Sin(2 * Math.PI * hertz * i / Rate);
        }
        return Math.Sqrt(c * c + s * s) * 2 / sound.Length / (8000.0 / 32768);
    }

    [Theory]
    [InlineData(200)]
    [InlineData(340)]
    [InlineData(470)]
    public void TheWantedPitchIsHeldExactly(double hertz)
    {
        var sound = Play(Rising(), _ => hertz, 20, 5);
        for (var second = 1; second < 19; second++)
        {
            var part = sound.AsSpan(second * Rate, Rate);
            Assert.InRange(Strength(part, hertz), 0.85, 1.1);
            // Nothing beside it: 6 Hz away there would be something if pieces climbed while the pitch is held.
            Assert.InRange(Strength(part, hertz - 6), 0, 0.12);
            Assert.InRange(Strength(part, hertz + 6), 0, 0.12);
        }
    }

    [Fact]
    public void ItNeitherClicksNorBeats()
    {
        var sound = Play(Rising(), t => 220 + 10 * t, 20, 8);
        // The steepest the recording gets is 0.244 * 2 pi * (f + 0.5 * 2 f + 0.3 * 5 f) / rate, which is 0.05 at 420 Hz.
        for (var i = 1; i < sound.Length; i++) Assert.InRange(Math.Abs(sound[i] - sound[i - 1]), 0, 0.06);
        var levels = Enumerable.Range(0, 199).Select(i => Math.Sqrt(sound.AsSpan(i * Rate / 10, Rate / 10).ToArray().Average(x => (double)x * x))).ToList();
        Assert.InRange(levels.Min() / levels.Max(), 0.75, 1);
    }

    [Fact]
    public void NoPlaceIsHeardAgainSoon()
    {
        var begins = new List<double>();
        Play(Rising(), _ => 340, 120, 3, begins);
        Assert.InRange(begins.Count, 120 / 1.6, 120 / 0.65);
        // 0.7 s is the shortest piece.
        for (var i = 1; i < begins.Count; i++)
            for (var back = 1; back <= Math.Min(3, i); back++) Assert.True(Math.Abs(begins[i] - begins[i - back]) > 0.69);
    }

    [Fact]
    public void TheSameSeedGivesTheSameSound()
    {
        var run = Rising();
        Assert.Equal(Play(run, t => 200 + 20 * t, 8, 4), Play(run, t => 200 + 20 * t, 8, 4));
        Assert.NotEqual(Play(run, t => 200 + 20 * t, 8, 4), Play(run, t => 200 + 20 * t, 8, 5));
    }

    [Fact]
    public void BeyondTheRecordingItsEndIsReadFaster()
    {
        var begins = new List<double>();
        var sound = Play(Rising(), _ => 800, 20, 5, begins);
        Assert.InRange(Strength(sound.AsSpan(5 * Rate, Rate), 800), 0.8, 1.1);
        Assert.All(begins, b => Assert.InRange(b, 18, 29.5));
    }

    [Fact]
    public void ItMakesNoGarbage()
    {
        var player = new RunPlayer(Rising(), Rate, 1);
        var scratch = new Scratch(Rate);
        var (left, right) = (new float[256], new float[256]);
        for (var i = 0; i < 1000; i++) player.Add(left, right, 300, 1, 1, scratch);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 5000; i++) player.Add(left, right, 300 + i * 0.02, 1, 1, scratch);
        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
    }

    [Fact]
    public void ARecordingThatIsTooShortIsRefused() =>
        Assert.Throws<InvalidDataException>(() => new Run(new SoundRun { File = "a.wav" }, new(Rate, new short[Rate])));
}
