namespace Weltgleis.Core.Sound;

/// <summary>A sounds.json with its recordings, ready to be played. It can be used in many trains.</summary>
public sealed class SoundSet
{
    /// <param name="clips">Gives the recording with a name.</param>
    public SoundSet(SoundDefinition definition, Func<string, SoundClip> clips)
    {
        if (definition.Problems() is [var problem, ..]) throw new InvalidDataException(problem);
        var all = definition.Files.Keys.ToDictionary(name => name, clips);
        Layers = [.. definition.Layers.Select(layer => new Layer(layer, all))];
    }

    internal IReadOnlyList<Layer> Layers { get; }
}

/// <summary>One sound with everything looked up.</summary>
internal sealed class Layer
{
    private readonly int _on;

    public Layer(SoundLayer source, IReadOnlyDictionary<string, SoundClip> clips)
    {
        Source = source;
        Runs = [.. source.Runs.Select(r => new Run(r, clips[r.File]))];
        For = [.. source.Runs.Select(r => r.For)];
        Shots = [.. source.Hits.Concat(source.Once).SelectMany(f => source.Each is { } each ? clips[f].Split(each) : [clips[f]])];
        Volume = [.. source.Volume.Select(v => new Curve(v))];
        Pitch = source.Pitch is null ? null : new Curve(source.Pitch);
        foreach (var kind in source.On) _on |= 1 << (int)kind;
    }

    public SoundLayer Source { get; }
    public Run[] Runs { get; }
    public double[] For { get; }
    public SoundClip[] Shots { get; }
    public Curve[] Volume { get; }
    public Curve? Pitch { get; }

    public bool IsHitBy(KnockKind kind) => (_on & 1 << (int)kind) != 0;

    public bool IsFor(SoundingVehicle vehicle) => Source.Only.Length == 0 || Source.Only.Contains(vehicle.Kind)
        || vehicle.Vehicle.Definition.Drive is not null && Source.Only.Contains("powered");

    /// <summary>The loudness as a factor, for the values of <see cref="SoundInput"/>.</summary>
    public float GainAt(ReadOnlySpan<float> values)
    {
        const double silence = -60;
        var decibels = 0.0;
        foreach (var curve in Volume)
        {
            var part = curve.At(values[(int)curve.Input]);
            if (part <= silence) return 0;
            decibels += part;
        }
        return decibels <= silence ? 0 : (float)Math.Pow(10, decibels / 20);
    }
}

/// <summary>A sound at one place of a train: what it does at the moment.</summary>
internal sealed class LayerPlayer
{
    private const double RingOut = 0.12; // s

    private readonly int _rate;
    private readonly Layer _layer;
    private readonly RunPlayer[] _runs;
    private readonly float[] _gains;
    private Dice _dice;
    private bool _isThere, _wasSilent = true;
    private bool? _wasAbove;
    private readonly int[] _lately;   // shots that were played last
    private int _shots;
    private double _pause;             // s until the next one by chance

    public LayerPlayer(Layer layer, int rate, int seed)
    {
        (_layer, _rate) = (layer, rate);
        _dice = new Dice((ulong)seed);
        _runs = [.. layer.Runs.Select((r, i) => new RunPlayer(r, rate, seed * 31 + i))];
        _gains = new float[_runs.Length];
        _lately = [.. Enumerable.Repeat(-1, Math.Min(layer.Shots.Length / 2, 8))];
        _pause = NextPause();
    }

    /// <summary>Adds the next samples.</summary>
    /// <param name="factor">For the loudness.</param>
    /// <param name="doppler">For the pitch.</param>
    public void Play(ReadOnlySpan<float> values, float factor, double doppler, ShotPlayer shots, Span<float> left, Span<float> right, Scratch scratch)
    {
        if (_layer.Source.When is { } when)
        {
            var value = values[(int)when.Input];
            var above = value > when.Above || value >= when.Below && _wasAbove == true;
            // How it is at the beginning is nothing that happens.
            if (_wasAbove is { } before && above != before && above != when.Falls && _dice.Next() < _layer.Source.Share)
                Shoot(shots, 0, _layer.GainAt(values) * factor, doppler);
            _wasAbove = above;
        }
        if (_layer.Source.Every is not null && (_pause -= (double)left.Length / _rate) <= 0)
        {
            _pause = NextPause();
            // Somewhere, now near and now far: up to 10 dB quieter (estimate).
            Shoot(shots, 0, _layer.GainAt(values) * factor * (float)_dice.Next(0.3, 1), doppler);
        }
        if (_runs.Length == 0) return;

        var gain = _layer.GainAt(values) * factor;
        if (gain > 0 && _wasSilent)
        {
            _isThere = _dice.Next() < _layer.Source.Share;
            foreach (var run in _runs) run.Again();
        }
        _wasSilent = gain == 0;
        if (!_isThere) gain = 0;

        double along = values[(int)_layer.Source.Along];
        for (var i = 0; i < _runs.Length; i++)
        {
            // Nothing real is cut off at once: it rings out (estimate).
            var wanted = Math.Max(gain * Weight(i, along), _gains[i] * (float)Math.Exp(-left.Length / (RingOut * _rate)));
            if (wanted < 1e-5f) wanted = 0;
            if (wanted == 0 && _gains[i] == 0)
            {
                _runs[i].Stop();
                continue;
            }
            _runs[i].Add(left, right, PitchOf(i, along, values) * doppler, _gains[i], wanted, scratch);
            _gains[i] = wanted;
        }
    }

    /// <summary>A wheel hits something.</summary>
    /// <param name="wait">Samples until then.</param>
    public void Hit(ReadOnlySpan<float> values, float factor, double doppler, ShotPlayer shots, KnockKind kind, int wait)
    {
        if (_layer.Source.Hits.Length > 0 && _layer.IsHitBy(kind)) Shoot(shots, wait, _layer.GainAt(values) * factor, doppler);
    }

    private double NextPause() => _layer.Source.Every is [var shortest, var longest] ? _dice.Next(shortest, longest) : 0;

    private void Shoot(ShotPlayer shots, int wait, float gain, double doppler)
    {
        if (gain < 1e-4f) return;
        var which = _dice.Below(_layer.Shots.Length);
        // None that was just heard.
        while (Array.IndexOf(_lately, which) >= 0) which = (which + 1) % _layer.Shots.Length;
        if (_lately.Length > 0) _lately[_shots++ % _lately.Length] = which;
        // No two blows are alike: 2 dB louder or quieter (estimate), and a little higher or lower.
        var vary = _layer.Source.Vary;
        shots.Start(_layer.Shots[which], wait, gain * (float)_dice.Next(0.8, 1.25), doppler * _dice.Next(1 - vary, 1 + vary));
    }

    /// <summary>How much of a run is heard. Two neighbours share the power.</summary>
    private float Weight(int i, double along)
    {
        var at = _layer.For;
        if (at.Length == 1) return 1;
        if (along <= at[0]) return i == 0 ? 1 : 0;
        if (along >= at[^1]) return i == at.Length - 1 ? 1 : 0;
        if (i + 1 < at.Length && along >= at[i] && along < at[i + 1]) return (float)Math.Cos((along - at[i]) / (at[i + 1] - at[i]) * Math.PI / 2);
        if (i > 0 && along >= at[i - 1] && along < at[i]) return (float)Math.Sin((along - at[i - 1]) / (at[i] - at[i - 1]) * Math.PI / 2);
        return 0;
    }

    private double PitchOf(int i, double along, ReadOnlySpan<float> values)
    {
        if (_layer.Pitch is { } pitch) return pitch.At(values[(int)pitch.Input]);
        var stretch = _layer.Source.Stretch;
        return stretch > 0 && _layer.For[i] > 0 ? Math.Clamp(along / _layer.For[i], 1 - stretch, 1 + stretch) : 1;
    }
}
