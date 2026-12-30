using Weltgleis.Core.Braking;
using Weltgleis.Core.Physics;
using Weltgleis.Core.Vehicles;

namespace Weltgleis.Core.Simulation;

/// <summary>What keeps the motors from pulling. The numbers are part of the API.</summary>
public enum TractionLock { None = 0, NeutralDirection = 1, NoCatenary = 2, ParkingBrake = 3, TrainBrake = 4 }

/// <summary>
/// A train as a rigid chain of vehicles on a line. The first vehicle leads. Runs with a fixed internal
/// time step, so results do not depend on the frame rate.
/// </summary>
public sealed class TrainSimulation
{
    public const double TimeStep = 0.01;

    private const double DynamicBrakeFadeSpeed = 1.5;    // m/s, below this the electric brake fades out (estimate)
    private const double TractionLockoutPressure = 4.5;  // bar, no traction while the train brake is applied (estimate)
    private const double ProtectedAdhesionShare = 0.95;  // slip and slide protection keep just below the limit
    private const double SlidingAdhesionShare = 0.7;     // spinning or locked wheels transmit less (estimate)
    private const double WheelInertiaShare = 0.2;        // rotating mass as share of vehicle mass
    private const double AfbGain = 0.2;                  // lever travel per m/s of speed error (estimate)
    private const double AfbIntegralGain = 0.03;         // lever travel per m of accumulated error (estimate)

    private readonly Vehicle[] _vehicles;
    private readonly ITrackProfile _track;
    private readonly BrakePipe _pipe;
    private double _pending;
    private double _force; // drive force requested from the motors, ramped, N
    private double _directPressure;
    private double _afbIntegral; // lever travel the AFB has learnt it needs on this gradient

    public TrainSimulation(IEnumerable<VehicleDefinition> consist, ITrackProfile track, double position = 0)
    {
        _vehicles = consist.Select(definition => new Vehicle(definition)).ToArray();
        if (_vehicles.Length == 0) throw new ArgumentException("A train needs at least one vehicle.");
        _track = track;
        Position = position;
        var length = 0.0;
        foreach (var vehicle in _vehicles)
        {
            vehicle.Offset = length + vehicle.Definition.Length / 2;
            length += vehicle.Definition.Length;
        }
        Length = length;
        _pipe = new BrakePipe(length, TimeStep);
    }

    public DriverControls Controls { get; } = new();
    public IReadOnlyList<Vehicle> Vehicles => _vehicles;
    public Vehicle Leader => _vehicles[0];
    public RailCondition RailCondition { get; set; }

    public double Length { get; }
    public double Mass => _vehicles.Sum(v => v.Definition.Mass);
    /// <summary>Position of the front of the train along the line, in metres.</summary>
    public double Position { get; private set; }
    /// <summary>Metres per second, positive towards increasing distance.</summary>
    public double Speed { get; private set; }
    public double Acceleration { get; private set; }

    /// <summary>The first reason why there would be no traction now, whatever the lever says.</summary>
    public TractionLock TractionLock =>
        Leader.Definition.Drive is { NeedsCatenary: true } && !_track.IsElectrifiedAt(Position - Leader.Offset) ? TractionLock.NoCatenary
        : Controls.ParkingBrake ? TractionLock.ParkingBrake
        : Leader.PipePressure < TractionLockoutPressure ? TractionLock.TrainBrake
        : Controls.Reverser == 0 ? TractionLock.NeutralDirection
        : TractionLock.None;

    public void SetBrakeMode(BrakeMode mode)
    {
        foreach (var vehicle in _vehicles) vehicle.Mode = mode;
    }

    /// <summary>Places a moving train on the line, for scenarios and tests.</summary>
    public void SetSpeed(double speed)
    {
        Speed = speed;
        foreach (var vehicle in _vehicles) vehicle.WheelSpeed = speed;
    }

    public void Advance(double seconds)
    {
        _pending += seconds;
        for (; _pending >= TimeStep - 1e-9; _pending -= TimeStep) Step();
    }

    private void Step()
    {
        _pipe.Step(Controls.BrakeValve, Controls.ServiceBrake);
        var directTarget = Math.Clamp(Controls.DirectBrake, 0, 1) * Distributor.MaxCylinderPressure;
        var directRate = Distributor.MaxCylinderPressure / 1.5 * TimeStep;
        _directPressure += Math.Clamp(directTarget - _directPressure, -directRate, directRate);
        UpdateDriveForce();

        var condition = Adhesion.ConditionFactor(RailCondition, Controls.Sander);
        var driving = 0.0;  // forces with a direction: motors and gravity
        var opposing = 0.0; // forces that can only work against movement
        var inertia = 0.0;

        foreach (var vehicle in _vehicles)
        {
            var definition = vehicle.Definition;
            var centre = Position - vehicle.Offset;
            vehicle.PipePressure = _pipe.PressureAt(vehicle.Offset);
            vehicle.Distributor.Step(vehicle.PipePressure, vehicle.Mode, TimeStep);

            var traction = 0.0;
            var dynamicBrake = 0.0;
            if (ReferenceEquals(vehicle, Leader) && definition.Drive is not null)
            {
                if (_force > 0) traction = _force * Controls.Reverser;
                if (_force < 0) dynamicBrake = -_force * Math.Min(1, Math.Abs(Speed) / DynamicBrakeFadeSpeed);
            }

            // Air brake. On the powered vehicle the electric brake replaces as much of it as it can.
            var automatic = vehicle.Distributor.CylinderPressure / Distributor.MaxCylinderPressure * vehicle.FullBrakeForce;
            var friction = Math.Max(0, automatic - dynamicBrake);
            var cylinder = friction / vehicle.FullBrakeForce * Distributor.MaxCylinderPressure;
            if (ReferenceEquals(vehicle, Leader))
            {
                friction = Math.Max(friction, _directPressure / Distributor.MaxCylinderPressure * vehicle.FullBrakeForce);
                cylinder = Math.Max(cylinder, _directPressure);
            }
            vehicle.CylinderPressure = cylinder;
            var parking = Controls.ParkingBrake ? definition.ParkingBrakeForce : 0;

            // Wheel and rail limit what can be transmitted.
            var limit = Adhesion.CurtiusKniffler(Speed) * definition.AdhesionUtilisation * condition
                * definition.Mass * Resistance.Gravity;
            var braking = dynamicBrake + friction + parking;
            var slipping = false;

            var transmittedTraction = traction;
            if (Math.Abs(traction) > limit)
            {
                slipping = true;
                var share = definition.HasWheelSlipProtection ? ProtectedAdhesionShare : SlidingAdhesionShare;
                transmittedTraction = Math.Sign(traction) * limit * share;
            }
            var transmittedBraking = braking;
            if (braking > limit && Math.Abs(Speed) > 0.1)
            {
                slipping = true;
                var share = definition.HasWheelSlideProtection ? ProtectedAdhesionShare : SlidingAdhesionShare;
                transmittedBraking = limit * share;
            }
            UpdateWheels(vehicle, traction - transmittedTraction, braking > limit && !definition.HasWheelSlideProtection);

            vehicle.TractiveForce = transmittedTraction;
            vehicle.DynamicBrakeForce = braking > 0 ? transmittedBraking * dynamicBrake / braking : 0;
            vehicle.IsSlipping = slipping;

            driving += transmittedTraction - definition.Mass * Resistance.Gravity * _track.GradientAt(centre);
            opposing += transmittedBraking + Resistance.Running(definition.Resistance, Speed)
                + Resistance.Curve(definition.Mass, _track.CurveRadiusAt(centre));
            inertia += definition.Mass * definition.RotatingMassFactor;
        }

        Integrate(driving, opposing, inertia);
        StopAtTrackEnds();
    }

    /// <summary>Buffer stops: the train cannot leave the line.</summary>
    private void StopAtTrackEnds()
    {
        var limited = Math.Max(Math.Min(Position, _track.End), _track.Start + Length);
        if (limited == Position) return;
        Position = limited;
        SetSpeed(0);
    }

    /// <summary>Follows the combined lever with the ramp rate and the force and power limits of the drive.</summary>
    private void UpdateDriveForce()
    {
        var drive = Leader.Definition.Drive;
        if (drive is null) return;
        var lever = Math.Clamp(Controls.CombinedLever, -1, 1);
        // With the AFB on, the lever only limits the traction; the AFB may also use the electric brake.
        if (Controls.AfbSpeed > 0 && lever >= 0)
        {
            var error = Controls.AfbSpeed - Math.Abs(Speed);
            var wanted = error * AfbGain + _afbIntegral;
            // Only learn near the target and while the output is not at a limit, to avoid overshoot.
            if (Math.Abs(error) < 2 && wanted > -1 && wanted < lever)
                _afbIntegral += error * AfbIntegralGain * TimeStep;
            lever = Math.Clamp(wanted, -1, lever);
        }
        else
            _afbIntegral = 0;
        var v = Math.Abs(Speed);
        var target = 0.0;
        if (lever > 0 && TractionLock == TractionLock.None && v < drive.MaxSpeed)
            target = lever * drive.MaxTractiveForce;
        else if (lever < 0)
            target = lever * drive.MaxDynamicBrakeForce;

        var step = drive.ForceRampRate * TimeStep;
        _force += Math.Clamp(target - _force, -step, step);

        // The power limit applies at once, not through the ramp.
        var speed = Math.Max(v, 0.1);
        _force = Math.Clamp(_force,
            -Math.Min(drive.MaxDynamicBrakeForce, drive.MaxDynamicBrakePower / speed),
            Math.Min(drive.MaxTractiveForce, drive.MaxPower / speed));
    }

    private void UpdateWheels(Vehicle vehicle, double excessTraction, bool locking)
    {
        var protectedSlip = vehicle.Definition.HasWheelSlipProtection;
        if (excessTraction != 0 && !protectedSlip)
        {
            // Unprotected wheels spin up as long as there is too much force.
            vehicle.WheelSpeed += excessTraction / (vehicle.Definition.Mass * WheelInertiaShare) * TimeStep;
        }
        else if (locking)
        {
            vehicle.WheelSpeed -= Math.Sign(vehicle.WheelSpeed) * Math.Min(Math.Abs(vehicle.WheelSpeed), 8 * TimeStep);
        }
        else
        {
            // Gripping wheels follow the train; after a slip they need a moment to get back.
            vehicle.WheelSpeed += Math.Clamp(Speed - vehicle.WheelSpeed, -8 * TimeStep, 8 * TimeStep);
        }
    }

    private void Integrate(double driving, double opposing, double inertia)
    {
        var before = Speed;
        double next;
        if (before == 0)
        {
            // At rest, brakes and friction hold the train until the driving force exceeds them.
            next = Math.Abs(driving) <= opposing ? 0 : (driving - Math.Sign(driving) * opposing) / inertia * TimeStep;
        }
        else
        {
            next = before + (driving - Math.Sign(before) * opposing) / inertia * TimeStep;
            if (Math.Sign(next) != Math.Sign(before) && Math.Abs(driving) <= opposing) next = 0;
        }
        Acceleration = (next - before) / TimeStep;
        Position += (before + next) / 2 * TimeStep;
        Speed = next;
    }
}
