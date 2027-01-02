using System.Numerics;
using System.Runtime.InteropServices;

namespace Weltgleis.Core.Sound;

/// <summary>Chance that is the same every time for the same seed, and makes no garbage.</summary>
internal struct Dice(ulong seed)
{
    private ulong _state = seed * 0x9E3779B97F4A7C15 + 0x1234567;

    /// <summary>From 0 to just below 1.</summary>
    public double Next()
    {
        // SplitMix64, public domain, https://prng.di.unimi.it/splitmix64.c
        var z = _state += 0x9E3779B97F4A7C15;
        z = (z ^ z >> 30) * 0xBF58476D1CE4E5B9;
        z = (z ^ z >> 27) * 0x94D049BB133111EB;
        return ((z ^ z >> 31) >> 11) * (1.0 / (1ul << 53));
    }

    public double Next(double from, double to) => from + (to - from) * Next();

    public int Below(int count) => (int)(Next() * count);
}

/// <summary>Memory to calculate in. One for everything that plays in the same thread.</summary>
internal sealed class Scratch(int rate)
{
    public readonly float[] Old = new float[rate], New = new float[rate], Weights = new float[1 << 16];
}

/// <summary>
/// Plays a recording for as long as it is needed and at any pitch, without an audible loop. It takes pieces of about a second from
/// places that sound nearly as wanted, reads each of them a little faster or slower so that the pitch is exactly right, and joins them
/// where the waves fit. No place is heard again soon. Everything that is heard is the recording, always forwards.
/// </summary>
internal sealed class RunPlayer(Run run, int rate, int seed)
{
    private const int Step = 256;              // samples between two looks at the pitch
    private const int Remembered = 14, Forbidden = 3;
    private const double ProbeLength = 0.06;   // s of the waves that have to fit
    private const double WavesToSeek = 1.5;
    private const double Spare = 1.25;         // a piece can be read faster than expected
    private const double UsualWave = 0.008;    // s, for recordings without a track

    /// <summary>A place in the recording that moves on while it is heard.</summary>
    private struct Voice
    {
        public double Place; // sample of the recording
        public double Speed; // samples of the recording for each one that is heard
        public int Left;     // samples until the speed is set again
    }

    private readonly (double Place, double Length)[] _used = new (double, double)[Remembered]; // in samples of the recording
    private int _count;
    private Dice _dice = new((ulong)seed);
    private Voice _now, _before;
    private int _untilNext, _faded, _fade;
    private float _likeness;
    private double _pitch, _growth; // and how much it changes in a second, as a share
    private bool _playing, _again;

    /// <summary>Forgets where it was, so that it begins at another place. What was heard lately stays forbidden.</summary>
    public void Stop() => _playing = false;

    /// <summary>Begins with the start of the recording again, if it has one, while the last sound still rings out.</summary>
    public void Again()
    {
        if (_playing && run.Start > 0) (_again, _untilNext) = (true, 0);
    }

    /// <summary>Where it begins next and where it is now, in seconds of the recording. For tests.</summary>
    internal double Second => _now.Place / run.Clip.Rate;
    internal int Pieces => _count;

    /// <summary>Adds the next samples to what is there already.</summary>
    /// <param name="right">Empty, or as long as the other one. A recording with one channel goes into both.</param>
    /// <param name="pitch">In hertz if the recording has a track, otherwise as a factor.</param>
    /// <param name="from">The loudness at the beginning, and <paramref name="to"/> that at the end, as factors.</param>
    public void Add(Span<float> left, Span<float> right, double pitch, float from, float to, Scratch scratch)
    {
        if (left.Length == 0) return;
        if (_playing)
        {
            // Where the pitch goes decides which place suits the next piece.
            var growth = Math.Clamp((pitch / _pitch - 1) * rate / left.Length, -1, 1);
            _growth += (growth - _growth) * Math.Min(1, left.Length / (0.1 * rate));
            _pitch = pitch;
        }
        else
        {
            (_pitch, _growth, _playing, _fade, _faded) = (pitch, 0, true, 0, 0);
            Begin(first: true, scratch);
        }

        var slope = (to - from) / left.Length;
        for (var done = 0; done < left.Length;)
        {
            if (_untilNext <= 0 || IsAtEnd()) Begin(first: false, scratch);
            var count = Math.Min(left.Length - done, _untilNext);
            count = Math.Min(count, Turn(ref _now));
            var fading = _faded < _fade;
            if (fading) count = Math.Min(Math.Min(count, _fade - _faded), Turn(ref _before));
            var l = left.Slice(done, count);
            var r = right.IsEmpty ? default : right.Slice(done, count);
            var gain = from + slope * done;
            if (fading) Mix(l, r, gain, slope);
            else Copy(l, r, gain, slope);
            _untilNext -= count;
            done += count;
        }
    }

    /// <summary>Whether the recording is over before the next piece has faded in, because the pitch rose faster than expected.</summary>
    private bool IsAtEnd() => _faded >= _fade && _now.Place + _now.Speed * (run.Fade * rate + Step) >= run.Clip.Left.Length;

    /// <summary>Samples until the speed of a voice has to be set again, which is done here when it is time.</summary>
    private int Turn(ref Voice voice)
    {
        if (voice.Left <= 0) (voice.Speed, voice.Left) = (SpeedAt(voice.Place), Step);
        return voice.Left;
    }

    private double SpeedAt(double place) => _pitch / run.PitchAt(place) * run.Clip.Rate / rate;

    private void Copy(Span<float> left, Span<float> right, float gain, float slope)
    {
        var (place, speed) = (_now.Place, _now.Speed);
        var (first, second) = (run.Clip.Left, run.Clip.Right ?? run.Clip.Left);
        for (var i = 0; i < left.Length; i++)
        {
            var at = Within(place + speed * i, first.Length, out var part);
            var g = gain + slope * i;
            left[i] += Read(first, at, part) * g;
            if (!right.IsEmpty) right[i] += Read(second, at, part) * g;
        }
        _now.Place = place + speed * left.Length;
        _now.Left -= left.Length;
    }

    private void Mix(Span<float> left, Span<float> right, float gain, float slope)
    {
        var (first, second) = (run.Clip.Left, run.Clip.Right ?? run.Clip.Left);
        for (var i = 0; i < left.Length; i++)
        {
            var at = Within(_now.Place + _now.Speed * i, first.Length, out var part);
            var old = Within(_before.Place + _before.Speed * i, first.Length, out var oldPart);
            var u = Blend((float)(_faded + i) / (_fade - 1));
            // Two sounds that are not alike are quieter together than one. This makes up for it.
            var g = (gain + slope * i) / MathF.Sqrt(u * u + (1 - u) * (1 - u) + 2 * _likeness * u * (1 - u));
            left[i] += (Read(first, at, part) * u + Read(first, old, oldPart) * (1 - u)) * g;
            if (!right.IsEmpty) right[i] += (Read(second, at, part) * u + Read(second, old, oldPart) * (1 - u)) * g;
        }
        _now.Place += _now.Speed * left.Length;
        _before.Place += _before.Speed * left.Length;
        _now.Left -= left.Length;
        _before.Left -= left.Length;
        _faded += left.Length;
    }

    private static float Blend(float share)
    {
        var s = MathF.Sin(share * (MathF.PI / 2));
        return s * s;
    }

    private static int Within(double place, int length, out float part)
    {
        var at = Math.Clamp((int)place, 1, length - 3);
        part = (float)(place - at);
        // Past the end: silence is better than a wild curve.
        if (part is < 0 or > 1) part = Math.Clamp(part, 0, 1);
        return at;
    }

    /// <summary>A smooth curve through four samples (Catmull-Rom).</summary>
    private static float Read(short[] samples, int at, float part)
    {
        const float scale = 1f / 32768;
        float a = samples[at - 1], b = samples[at], c = samples[at + 1], d = samples[at + 2];
        return (b + 0.5f * part * (c - a + part * (2 * a - 5 * b + 4 * c - d + part * (3 * (b - c) + d - a)))) * scale;
    }

    /// <summary>Goes on to the next piece.</summary>
    private void Begin(bool first, Scratch scratch)
    {
        var starts = run.Start > 0 && (first || _again);
        _again = false;
        var seconds = starts ? run.Start : _dice.Next(run.Shortest, run.Longest);
        var fade = (int)(run.Fade * rate);
        var ahead = Math.Exp(Math.Clamp(_growth * seconds / 2, -0.3, 0.3));
        var place = starts ? 0 : Choose(_pitch * ahead, seconds + 2 * run.Fade, scratch);
        if (!first)
        {
            place = Fit(place, fade, scratch);
            (_before, _fade, _faded) = (_now, fade, 0);
        }
        _now = new Voice { Place = place };
        _untilNext = (int)(seconds * rate);
        _used[_count++ % Remembered] = (place, seconds * run.Clip.Rate);
    }

    /// <summary>A place whose own pitch is near the wanted one, and that was not heard lately.</summary>
    private double Choose(double pitch, double seconds, Scratch scratch)
    {
        var wanted = (float)Math.Log(pitch);
        var weights = scratch.Weights.AsSpan(0, Math.Min(run.Places, scratch.Weights.Length));
        for (var turn = 0; turn < 2; turn++)
        {
            foreach (var wider in (ReadOnlySpan<double>)[1, 1.3, 1.6, 2])
                foreach (var forbid in (ReadOnlySpan<bool>)[true, false])
                {
                    // Something that was just heard is only taken when nothing else is near.
                    if (!forbid && wider < 2) continue;
                    if (Weigh(weights, wanted, run.HasTrack ? run.Width * wider : 1, seconds * Spare, forbid) is var (count, sum) && (count > 25 || !forbid && count > 0)) return Draw(weights, sum);
                }
            wanted = Math.Clamp(wanted, run.Lowest, run.Highest);
        }
        // The recording is hardly longer than a piece.
        return 0;
    }

    /// <summary>How much each place suits. Gives back how many do at all, and the sum.</summary>
    private (int Count, double Sum) Weigh(Span<float> weights, float wanted, double width, double seconds, bool forbid)
    {
        var (count, sum) = (0, 0.0);
        var length = seconds / Spare * run.Clip.Rate;
        for (var i = 0; i < weights.Length; i++)
        {
            weights[i] = 0;
            var away = run.HasTrack ? run.Logs[i] - wanted : 0;
            if (Math.Abs(away) >= width || !run.IsGood(i, seconds)) continue;
            var place = run.PlaceAt(i);
            var age = 60;
            var free = true;
            for (var back = 1; back <= Math.Min(_count, Remembered); back++)
            {
                var used = _used[(_count - back) % Remembered];
                if (back <= Forbidden && place + length >= used.Place && place <= used.Place + used.Length) free = false;
                if (age == 60 && Math.Abs(place - used.Place) < used.Length * 0.6) age = back;
            }
            if (forbid && !free) continue;
            var near = away / run.Width;
            var weight = (float)(age * age * Math.Exp(-near * near));
            weights[i] = weight;
            sum += weight;
            count++;
        }
        return (count, sum);
    }

    private double Draw(ReadOnlySpan<float> weights, double sum)
    {
        var left = _dice.Next() * sum;
        var last = 0;
        for (var i = 0; i < weights.Length; i++)
        {
            if (weights[i] == 0) continue;
            last = i;
            if ((left -= weights[i]) <= 0) break;
        }
        return run.PlaceAt(last);
    }

    /// <summary>Moves a place by up to one and a half waves, to where it goes best with what is heard now.</summary>
    private double Fit(double place, int fade, Scratch scratch)
    {
        var wave = run.HasTrack ? 1 / _pitch : UsualWave;
        var seek = Math.Min((int)(rate * wave * WavesToSeek) + 2, scratch.New.Length - fade);
        var old = scratch.Old.AsSpan(0, fade);
        var fresh = scratch.New.AsSpan(0, fade + seek);
        Preview(old, _now.Place);
        Preview(fresh, place);
        var probe = Math.Min((int)(ProbeLength * rate), fade);
        var from = (fade - probe) / 2;
        var pattern = old.Slice(from, probe);
        var (best, shift) = (float.NegativeInfinity, 0);
        for (var d = 0; d < seek; d += 2)
        {
            var part = fresh.Slice(from + d, probe);
            var (both, own) = Products(pattern, part);
            var fit = both / MathF.Sqrt(own + 1e-9f);
            if (fit > best) (best, shift) = (fit, d);
        }
        var (shared, ownNew) = Products(old, fresh.Slice(shift, fade));
        var ownOld = Products(old, old).Both;
        _likeness = Math.Clamp(shared / MathF.Sqrt(ownNew * ownOld + 1e-12f), 0, 1);
        return place + shift * SpeedAt(place);
    }

    /// <summary>What will be heard from a place on, if the pitch stays.</summary>
    private void Preview(Span<float> into, double place)
    {
        var samples = run.Clip.Left;
        for (var start = 0; start < into.Length; start += Step)
        {
            var speed = SpeedAt(place);
            var count = Math.Min(Step, into.Length - start);
            for (var i = 0; i < count; i++)
            {
                var at = Within(place + speed * i, samples.Length, out var part);
                into[start + i] = Read(samples, at, part);
            }
            place += speed * count;
        }
    }

    /// <summary>The sum of the products of two pieces, and that of the second with itself.</summary>
    private static (float Both, float Own) Products(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        var x = MemoryMarshal.Cast<float, Vector<float>>(a);
        var y = MemoryMarshal.Cast<float, Vector<float>>(b);
        var (both, own) = (Vector<float>.Zero, Vector<float>.Zero);
        for (var i = 0; i < x.Length; i++)
        {
            both += x[i] * y[i];
            own += y[i] * y[i];
        }
        var (sum, self) = (Vector.Sum(both), Vector.Sum(own));
        for (var i = x.Length * Vector<float>.Count; i < a.Length; i++)
        {
            sum += a[i] * b[i];
            self += b[i] * b[i];
        }
        return (sum, self);
    }
}
