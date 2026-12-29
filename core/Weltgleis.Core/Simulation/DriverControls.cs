using Weltgleis.Core.Braking;

namespace Weltgleis.Core.Simulation;

/// <summary>Everything the driver can operate. Every property must also be registered as a variable.</summary>
public sealed class DriverControls
{
    /// <summary>+1 full traction, 0 off, -1 full electric brake.</summary>
    public double CombinedLever { get; set; }
    /// <summary>Target of the automatic drive and brake control in m/s, 0 = off.</summary>
    public double AfbSpeed { get; set; }
    public BrakeValvePosition BrakeValve { get; set; } = BrakeValvePosition.Running;
    /// <summary>Strength of service braking on the driver's brake valve, 0 to 1.</summary>
    public double ServiceBrake { get; set; }
    /// <summary>Locomotive-only air brake, 0 to 1.</summary>
    public double DirectBrake { get; set; }
    public bool ParkingBrake { get; set; }
    public bool Sander { get; set; }
    /// <summary>1 forwards, 0 neutral, -1 backwards.</summary>
    public int Reverser { get; set; }
}
