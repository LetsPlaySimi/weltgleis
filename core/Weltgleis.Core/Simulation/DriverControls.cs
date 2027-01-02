using Weltgleis.Core.Braking;

namespace Weltgleis.Core.Simulation;

/// <summary>The key that turns a cab on. The numbers are part of the API.</summary>
public enum DriverKey { Out = 0, Inserted = 1, On = 2 }

/// <summary>Everything the driver can operate. Every property must also be registered as a variable.</summary>
public sealed class DriverControls
{
    /// <summary>
    /// Up to this speed in m/s the key and the direction can be moved. An estimate: slow enough to be harmless, but a train that rolls
    /// on a slope without brakes, hardly to be seen, is not a reason to refuse.
    /// </summary>
    public const double LockSpeed = 5 / 3.6;

    /// <summary>+1 full traction, 0 off, -1 full electric brake.</summary>
    public double CombinedLever { get; set; }
    /// <summary>Target of the automatic drive and brake control in m/s, 0 = off.</summary>
    public double AfbSpeed { get; set; }
    public BrakeValvePosition BrakeValve { get; set; } = BrakeValvePosition.Running;
    /// <summary>Strength of service braking on the driver's brake valve, 0 to 1.</summary>
    public double ServiceBrake { get; set; }
    /// <summary>The ends of <see cref="BrakeLever"/>.</summary>
    public const double LeverFill = -1, LeverEmergency = 2;

    /// <summary>
    /// The driver's brake valve as one lever: -1 fills, 0 is the running position, up to 1 brakes more and more, 2 is the
    /// emergency brake. Between 1 and 1.5 it stays at full service.
    /// </summary>
    public double BrakeLever
    {
        get => BrakeValve switch
        {
            BrakeValvePosition.Release => LeverFill,
            BrakeValvePosition.Service => ServiceBrake,
            BrakeValvePosition.Emergency => LeverEmergency,
            _ => 0,
        };
        set
        {
            BrakeValve = value <= -0.5 ? BrakeValvePosition.Release : value < 0.01 ? BrakeValvePosition.Running
                : value < 1.5 ? BrakeValvePosition.Service : BrakeValvePosition.Emergency;
            ServiceBrake = Math.Clamp(value, 0, 1);
        }
    }

    /// <summary>Locomotive-only air brake, 0 to 1.</summary>
    public double DirectBrake { get; set; }

    /// <summary>Joins the vehicles that need an overhead line to it. Without it they neither pull nor brake electrically.</summary>
    public bool MainSwitch { get; set; } = true;
    /// <summary>Whether the compressors may run when the train needs air.</summary>
    public bool Compressor { get; set; } = true;
    public bool HornLow { get; set; }
    public bool HornHigh { get; set; }
    public WiperMode Wiper { get; set; }

    /// <summary>Lets the passengers open the doors on one side, as seen from the leading cab.</summary>
    public bool ReleaseDoorsLeft { get; set; }
    public bool ReleaseDoorsRight { get; set; }
    /// <summary>Opens all released doors while it is held.</summary>
    public bool OpenDoors { get; set; }
    /// <summary>Takes the release back, which closes all doors.</summary>
    public bool CloseDoors
    {
        get;
        set
        {
            field = value;
            if (value) ReleaseDoorsLeft = ReleaseDoorsRight = false;
        }
    }

    public bool ParkingBrake { get; set; }
    public bool Sander { get; set; }
    /// <summary>1 forwards, 0 neutral, -1 backwards. Stays neutral while the key is not turned.</summary>
    public int Reverser
    {
        get;
        set => field = Key == DriverKey.On ? value : 0;
    }

    /// <summary>Only a turned key lets the driver choose a direction. Turning it back makes it neutral.</summary>
    public DriverKey Key
    {
        get;
        set
        {
            field = value;
            if (value != DriverKey.On) Reverser = 0;
        }
    } = DriverKey.On;
}
