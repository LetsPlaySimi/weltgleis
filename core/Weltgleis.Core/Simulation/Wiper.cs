namespace Weltgleis.Core.Simulation;

/// <summary>How the windscreen wipers run. The numbers are part of the API.</summary>
public enum WiperMode { Off = 0, Interval = 1, Slow = 2, Fast = 3 }

/// <summary>
/// The windscreen wiper of the leading cab. A wipe that has begun is always finished. The times are measured in two recordings from
/// cabs of freight locomotives (docs/sound.md).
/// </summary>
public sealed class Wiper
{
    public const double SlowWipe = 2.5, FastWipe = 1.79, IntervalTime = 7.65; // s, there and back

    private double _sinceWipe = IntervalTime;

    /// <summary>How much of a wipe is done, from 0 to 1, where 0 is at rest.</summary>
    public double Phase { get; private set; }
    /// <summary>Where the blade is: 0 at rest, 1 at the other end.</summary>
    public double Position => 1 - Math.Abs(1 - 2 * Phase);

    internal void Step(WiperMode mode, double step)
    {
        _sinceWipe += step;
        if (Phase == 0)
        {
            if (mode == WiperMode.Off || mode == WiperMode.Interval && _sinceWipe < IntervalTime) return;
            _sinceWipe = 0;
        }
        Phase += step / (mode == WiperMode.Fast ? FastWipe : SlowWipe);
        if (Phase < 1) return;
        // Without a pause the next wipe follows at once.
        Phase = mode is WiperMode.Slow or WiperMode.Fast ? Phase - 1 : 0;
        if (Phase > 0) _sinceWipe = 0;
    }
}
