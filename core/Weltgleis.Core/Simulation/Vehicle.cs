using Weltgleis.Core.Braking;
using Weltgleis.Core.Vehicles;

namespace Weltgleis.Core.Simulation;

/// <summary>One vehicle of a train and its current state.</summary>
public sealed class Vehicle(VehicleDefinition definition, bool turned = false)
{
    /// <summary>
    /// Retarding force per kilogram of braked weight at full cylinder pressure, in N/kg. Calibrated so that a
    /// vehicle braked to 80 % stops from 120 km/h in about 1000 m. See docs/physics.md.
    /// </summary>
    public const double BrakeForcePerBrakedKilogram = 0.78;

    public VehicleDefinition Definition { get; } = definition;
    /// <summary>Whether its rear end is in front.</summary>
    public bool Turned { get; } = turned;
    public BrakeMode Mode { get; set; } = BrakeMode.P;
    public Distributor Distributor { get; } = new();

    /// <summary>Distance from the front of the train to the middle of this vehicle.</summary>
    public double Offset { get; internal set; }
    public double PipePressure { get; internal set; } = BrakePipe.RunningPressure;
    public double CylinderPressure { get; internal set; }
    public double TractiveForce { get; internal set; }     // N, positive towards increasing distance
    public double DynamicBrakeForce { get; internal set; } // N, always positive
    /// <summary>What is asked of the motors in N: ramped, positive for traction and negative for the electric brake.</summary>
    internal double DriveForce { get; set; }
    /// <summary>Circumferential speed of the wheels in m/s. Differs from the train speed when slipping or sliding.</summary>
    public double WheelSpeed { get; internal set; }
    public bool IsSlipping { get; internal set; }

    /// <summary>The doors on the left and right in the direction of the train, or null without doors for passengers.</summary>
    public DoorSide? DoorsLeft { get; internal init; }
    public DoorSide? DoorsRight { get; internal init; }
    /// <summary>From 0, standing, to 1, at full speed.</summary>
    public double CompressorSpeed { get; internal set; }

    /// <summary>In kg, for the present brake position.</summary>
    public double BrakedWeight => Mode switch
    {
        BrakeMode.G => Definition.BrakeWeight.G,
        BrakeMode.R => Definition.BrakeWeight.R,
        _ => Definition.BrakeWeight.P,
    };

    public double FullBrakeForce => BrakeForcePerBrakedKilogram * BrakedWeight;
}
