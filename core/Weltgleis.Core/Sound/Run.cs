namespace Weltgleis.Core.Sound;

/// <summary>A recording together with what <see cref="RunPlayer"/> has to know about it. All players of the sound share it.</summary>
internal sealed class Run
{
    /// <summary>Places per second where a piece can begin.</summary>
    public const int Grid = 100;

    private readonly float[] _hertz;
    private readonly double _perSample;
    private readonly int[] _good; // how many good places there are before each one

    public Run(SoundRun sound, SoundClip clip)
    {
        (Clip, Shortest, Longest, Fade, Width) = (clip, sound.Shortest, sound.Longest, Math.Min(sound.Fade, 0.8), sound.Width);
        if (sound.Start > 0 && sound.Start + 2 * Fade > clip.Seconds) throw new InvalidDataException("The recording is shorter than its start.");
        Start = sound.Start;
        Places = Math.Max(1, (int)(clip.Seconds * Grid));
        HasTrack = sound.Track is not null;
        _hertz = HasTrack ? [.. sound.Track!.Hertz.Select(h => (float)h)] : [1, 1];
        _perSample = HasTrack ? 1 / (sound.Track!.Step * clip.Rate) : 0;
        Logs = new float[Places];
        for (var i = 0; i < Places; i++) Logs[i] = MathF.Log(PitchAt(PlaceAt(i)));
        _good = new int[Places + 1];
        for (var i = 0; i < Places; i++)
        {
            var second = (double)i / Grid;
            _good[i + 1] = _good[i] + (sound.Use.Length == 0 || sound.Use.Any(u => second >= u[0] && second < u[1]) ? 1 : 0);
        }
        var pitches = Enumerable.Range(0, Places).Where(i => IsGood(i)).Select(i => Logs[i]).Order().ToArray();
        if (!Enumerable.Range(0, Places).Any(i => IsGood(i, (Longest + 2 * Fade) * 1.25))) throw new InvalidDataException("The recording is too short for its pieces.");
        // Beyond what was recorded, places near its end are taken.
        (Lowest, Highest) = pitches.Length == 0 ? (0, 0) : (pitches[0], pitches[(int)(pitches.Length * 0.9)]);
    }

    public SoundClip Clip { get; }
    public double Shortest { get; }
    public double Longest { get; }
    public double Fade { get; }
    public double Width { get; }
    public double Start { get; }
    public bool HasTrack { get; }
    public int Places { get; }
    /// <summary>The logarithm of the pitch at each place.</summary>
    public float[] Logs { get; }
    public float Lowest { get; }
    public float Highest { get; }

    public double PlaceAt(int i) => (double)i * Clip.Rate / Grid;

    public bool IsGood(int place) => _good[place + 1] > _good[place];

    /// <summary>Whether a piece from a place on is good to its end.</summary>
    public bool IsGood(int place, double seconds)
    {
        var end = place + (int)(seconds * Grid) + 1;
        return end < Places && _good[end] - _good[place] == end - place;
    }

    /// <summary>The pitch of the recording at a sample, or 1 if it has no track.</summary>
    public float PitchAt(double sample)
    {
        var at = Math.Max(0, sample * _perSample);
        var i = (int)at;
        if (i >= _hertz.Length - 1) return _hertz[^1];
        return _hertz[i] + (_hertz[i + 1] - _hertz[i]) * (float)(at - i);
    }
}
