using Weltgleis.Core.Protection;
using static Weltgleis.Core.Units.SpeedConversion;

namespace Weltgleis.Protection.Germany;

/// <summary>
/// The Sifa asks every 30 seconds whether the driver is awake, first with a lamp, then with a tone, at last with the brake. Times after
/// UIC 641, see docs/train-protection.md. A real driver keeps a pedal down and lets go of it for a moment. Here the pedal counts as held
/// down, and a press stands for that moment.
/// </summary>
public sealed class Sifa
{
    public const double LampAfter = 30, ToneAfter = LampAfter + 2.5, BrakeAfter = ToneAfter + 2.5; // s
    private static readonly double ActiveAbove = ToMetresPerSecond(3);

    private double _silent; // s without a sign of life
    private bool _was;

    /// <summary>Whether the pedal is pressed now.</summary>
    public bool Pedal { get; set; }
    public bool Lamp => _silent >= LampAfter;
    public bool Tone => _silent >= ToneAfter;
    public bool Brakes { get; private set; }

    /// <param name="leverAtZero">In Germany the power lever has to go to zero before the brake lets go.</param>
    public void Step(double seconds, double speed, bool leverAtZero)
    {
        var pressed = Pedal && !_was;
        _was = Pedal;
        if (Brakes)
        {
            if (!Pedal || !leverAtZero) return;
            Brakes = false;
            _silent = 0;
            return;
        }
        _silent = pressed || Math.Abs(speed) <= ActiveAbove ? 0 : _silent + seconds;
        // Steps add up with a tiny error, and the times should be the same everywhere.
        Brakes = _silent >= BrakeAfter - 1e-6;
    }

    public ProtectionNotice? Notice =>
        Brakes ? new($"Forced braking: the Sifa had no sign of life for {BrakeAfter:0} seconds.",
            "Put the power lever to zero, then", ProtectionAction.Alive, true)
        : Lamp ? new("The Sifa asks whether you are awake.", "", ProtectionAction.Alive, Tone)
        : null;
}
