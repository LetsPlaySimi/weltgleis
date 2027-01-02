namespace Weltgleis.Core.Sound;

/// <summary>Plays short recordings once, several at the same time, each beginning at its exact sample.</summary>
internal sealed class ShotPlayer(int rate, int most)
{
    private struct Shot
    {
        public SoundClip? Clip;
        public double Place, Speed; // in samples of the recording
        public float Gain;
        public int Wait;            // samples until it begins
    }

    private readonly Shot[] _shots = new Shot[most];

    /// <param name="wait">Samples until it begins.</param>
    /// <param name="pitch">As a factor.</param>
    public void Start(SoundClip clip, int wait, float gain, double pitch)
    {
        // Without a free place the quietest makes room, which is most often one that has nearly faded away.
        var (place, lowest) = (0, float.MaxValue);
        for (var i = 0; i < _shots.Length; i++)
        {
            var left = _shots[i].Clip is { } old ? _shots[i].Gain * (float)(1 - _shots[i].Place / old.Left.Length) : -1;
            if (left < lowest) (place, lowest) = (i, left);
        }
        if (lowest < gain) _shots[place] = new() { Clip = clip, Speed = pitch * clip.Rate / rate, Gain = gain, Wait = wait };
    }

    public void Clear() => Array.Clear(_shots);

    /// <summary>Adds the next samples to what is there already.</summary>
    public void Add(Span<float> left, Span<float> right)
    {
        for (var s = 0; s < _shots.Length; s++)
        {
            ref var shot = ref _shots[s];
            if (shot.Clip is not { } clip) continue;
            var begin = Math.Min(shot.Wait, left.Length);
            shot.Wait -= begin;
            var (first, second) = (clip.Left, clip.Right ?? clip.Left);
            var gain = shot.Gain / 32768;
            for (var i = begin; i < left.Length; i++)
            {
                var at = (int)shot.Place;
                if (at >= first.Length - 1)
                {
                    shot.Clip = null;
                    break;
                }
                var part = (float)(shot.Place - at);
                left[i] += (first[at] + (first[at + 1] - first[at]) * part) * gain;
                if (!right.IsEmpty) right[i] += (second[at] + (second[at + 1] - second[at]) * part) * gain;
                shot.Place += shot.Speed;
            }
        }
    }
}
