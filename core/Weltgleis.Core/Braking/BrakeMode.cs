namespace Weltgleis.Core.Braking;

/// <summary>Brake position of a vehicle: G (slow, freight), P (passenger), R (rapid).</summary>
public enum BrakeMode { G, P, R }

public enum BrakeValvePosition
{
    /// <summary>Refills the brake pipe quickly.</summary>
    Release,
    /// <summary>Keeps the brake pipe at its normal pressure.</summary>
    Running,
    /// <summary>Lowers the brake pipe by the amount set on the valve.</summary>
    Service,
    /// <summary>Holds the current pressure.</summary>
    Lap,
    /// <summary>Vents the brake pipe completely.</summary>
    Emergency,
}
