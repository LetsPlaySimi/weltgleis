using Weltgleis.Core.Variables;

namespace Weltgleis.Core.Protection;

/// <summary>How much a train watches its driver.</summary>
public enum ProtectionLevel
{
    Off,
    /// <summary>Only whether the driver is awake.</summary>
    Vigilance,
    /// <summary>Also whether the driver obeys the signals.</summary>
    Full,
}

public enum LampColour { Blue, Yellow, Red, White }

/// <summary>A lamp of a train protection system. It is lit while its variable is not 0.</summary>
/// <param name="Label">What is written on it.</param>
public sealed record ProtectionLamp(string Variable, string Label, LampColour Colour);

/// <summary>What a driver can say to a train protection system. The game gives each of them a key and a button.</summary>
public enum ProtectionAction
{
    /// <summary>I am awake.</summary>
    Alive,
    /// <summary>I have seen the signal.</summary>
    Acknowledge,
    /// <summary>Let go: of a restriction that no longer applies, or of the brake.</summary>
    Release,
    /// <summary>I am allowed to pass this signal at stop.</summary>
    Override,
}

/// <summary>A button or pedal of a train protection system. Its variable is 1 while it is pressed.</summary>
/// <param name="Name">What the driver calls it.</param>
public sealed record ProtectionControl(ProtectionAction Action, string Variable, string Name);

/// <summary>Something to tell a player who does not know the system.</summary>
/// <param name="Text">What is going on, in one sentence.</param>
/// <param name="Advice">What to do, or empty.</param>
/// <param name="Action">The control that helps now, or null.</param>
/// <param name="Urgent">Whether the train brakes or is about to.</param>
public sealed record ProtectionNotice(string Text, string Advice = "", ProtectionAction? Action = null, bool Urgent = false);

/// <summary>
/// Equipment that watches the driver and can stop the train. Every country has its own, so the core knows only this much about it.
/// </summary>
public interface ITrainProtection
{
    /// <summary>In the order in which they sit side by side. Empty if the system is off.</summary>
    IReadOnlyList<ProtectionLamp> Lamps { get; }
    IReadOnlyList<ProtectionControl> Controls { get; }

    /// <summary>Whether it applies the emergency brake now and keeps the motors from pulling.</summary>
    bool Brakes { get; }
    /// <summary>The speed in m/s it allows here because of a signal, or null if only the limits of the train apply.</summary>
    double? SupervisedSpeed { get; }
    ProtectionNotice? Notice { get; }

    /// <summary>A tone that calls a sleepy driver.</summary>
    bool VigilanceTone { get; }
    /// <summary>The horn of the system that watches the signals.</summary>
    bool Horn { get; }

    /// <summary>Publishes all controls and lamps, also those of a system that is off: cabs refer to them.</summary>
    void Register(VariableRegistry registry);

    /// <summary>Called after every step of the simulation, before the signals react to where the train is now.</summary>
    /// <param name="seconds">Length of the step.</param>
    /// <param name="from">Where the front of the train was before it. It is at the position of the train now.</param>
    void Step(double seconds, double from);
}
