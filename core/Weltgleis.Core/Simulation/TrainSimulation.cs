using Weltgleis.Core.Braking;
using Weltgleis.Core.Physics;
using Weltgleis.Core.Protection;
using Weltgleis.Core.Vehicles;

namespace Weltgleis.Core.Simulation;

/// <summary>What keeps the motors from pulling. The numbers are part of the API.</summary>
public enum TractionLock { None = 0, NeutralDirection = 1, NoCatenary = 2, ParkingBrake = 3, TrainBrake = 4, NoDrive = 5, NoKey = 6, MainSwitch = 7, Protection = 8, Doors = 9 }

/// <summary>
/// A train as a rigid chain of vehicles on a line. The first vehicle leads, and all vehicles with a drive
/// follow its lever. Runs with a fixed internal time step, so results do not depend on the frame rate.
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
    private const double CompressorStartTime = 1.5;      // s until it runs at full speed, and until it stands again (estimate)

    /// <summary>Doors can be released up to this speed in m/s, and close by themselves above it. An estimate for "at a standstill".</summary>
    public const double DoorSpeed = 3 / 3.6;

    private readonly Vehicle[] _vehicles;
    private readonly ITrackProfile _track;
    private readonly BrakePipe _pipe;
    private double _pending;
    private double _directPressure;
    private double _afbIntegral; // lever travel the AFB has learnt it needs on this gradient

    public TrainSimulation(IEnumerable<VehicleDefinition> consist, ITrackProfile track, double position = 0)
        : this(consist.Select(definition => new CoupledVehicle(definition)), track, position)
    {
    }

    public TrainSimulation(IEnumerable<CoupledVehicle> consist, ITrackProfile track, double position = 0)
    {
        _vehicles = consist.Select((v, i) => new Vehicle(v.Definition, v.Turned)
        {
            DoorsLeft = v.Definition.Doors is { } left ? new(left, Patience(2 * i)) : null,
            DoorsRight = v.Definition.Doors is { } right ? new(right, Patience(2 * i + 1)) : null,
        }).ToArray();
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
        Air = new AirSupply(_vehicles.Count(v => v.Definition.Drive is not null));
        HasDoors = _vehicles.Any(v => v.DoorsLeft is not null);
        HasMainSwitch = _vehicles.Any(v => v.Definition.Drive is { NeedsCatenary: true });

        // Passengers do not all press the button at once: 0.3 to 2.3 s, always the same for the same train (estimate).
        static double Patience(int side) => 0.3 + side * 0.618 % 1 * 2;
    }

    public DriverControls Controls { get; } = new();
    public IReadOnlyList<Vehicle> Vehicles => _vehicles;
    public Vehicle Leader => _vehicles[0];
    /// <summary>The vehicle whose motors the displays show: the first with a drive, which is not the leader behind a driving trailer.</summary>
    public Vehicle Motor => _vehicles.FirstOrDefault(v => v.Definition.Drive is not null) ?? Leader;
    public RailCondition RailCondition { get; set; }
    /// <summary>What watches the driver, or null.</summary>
    public ITrainProtection? Protection { get; set; }
    public AirSupply Air { get; }
    public Wiper Wiper { get; } = new();
    public bool HasDoors { get; }
    public bool HasMainSwitch { get; }
    /// <summary>Whether no door is released and all are closed.</summary>
    public bool DoorsLocked => !HasDoors || !Controls.ReleaseDoorsLeft && !Controls.ReleaseDoorsRight
        && _vehicles.All(v => v.DoorsLeft is not { Position: > 0 } && v.DoorsRight is not { Position: > 0 });
    /// <summary>Whether the horns are heard: they need air.</summary>
    public bool HornLowSounds => Controls.HornLow && Air.Pressure > AirSupply.HornPressure;
    public bool HornHighSounds => Controls.HornHigh && Air.Pressure > AirSupply.HornPressure;

    /// <summary>What all motors together pull, in N, positive towards increasing distance.</summary>
    public double TractiveForce => _vehicles.Sum(v => v.TractiveForce);
    /// <summary>What all electric brakes together hold, in N, always positive.</summary>
    public double DynamicBrakeForce => _vehicles.Sum(v => v.DynamicBrakeForce);
    /// <summary>What they could do at best, in N.</summary>
    public double MaxTractiveForce => _vehicles.Sum(v => v.Definition.Drive?.MaxTractiveForce ?? 0);
    public double MaxDynamicBrakeForce => _vehicles.Sum(v => v.Definition.Drive?.MaxDynamicBrakeForce ?? 0);

    public double Length { get; }
    public double Mass => _vehicles.Sum(v => v.Definition.Mass);
    /// <summary>Braked weight in the present brake position as a percentage of the mass, the usual measure of how well a train brakes.</summary>
    public double BrakedWeightPercentage => _vehicles.Sum(v => v.BrakedWeight) / Mass * 100;
    /// <summary>What the slowest vehicle allows in m/s, or 0 if no vehicle says.</summary>
    public double MaxSpeed => _vehicles.Min(v => v.Definition.TopSpeed) ?? 0;
    /// <summary>Position of the front of the train along the line, in metres.</summary>
    public double Position { get; private set; }
    /// <summary>Metres per second, positive towards increasing distance.</summary>
    public double Speed { get; private set; }
    public double Acceleration { get; private set; }

    /// <summary>The first reason why there would be no traction now, whatever the lever says.</summary>
    public TractionLock TractionLock =>
        _vehicles.All(v => v.Definition.Drive is null) ? TractionLock.NoDrive
        : !_vehicles.Any(HasSupply) ? TractionLock.NoCatenary
        : !_vehicles.Any(HasPower) ? TractionLock.MainSwitch
        : Controls.Key != DriverKey.On ? TractionLock.NoKey
        : Protection?.Brakes == true ? TractionLock.Protection
        : !DoorsLocked ? TractionLock.Doors
        : Controls.ParkingBrake ? TractionLock.ParkingBrake
        : Leader.PipePressure < TractionLockoutPressure ? TractionLock.TrainBrake
        : Controls.Reverser == 0 ? TractionLock.NeutralDirection
        : TractionLock.None;

    /// <summary>Whether a vehicle has motors and power for them.</summary>
    private bool HasSupply(Vehicle vehicle) => vehicle.Definition.Drive is { } drive
        && (!drive.NeedsCatenary || _track.IsElectrifiedAt(Position - vehicle.Offset));

    private bool HasPower(Vehicle vehicle) => HasSupply(vehicle) && IsSwitchedOn(vehicle.Definition.Drive!);
    private bool IsSwitchedOn(Drive drive) => Controls.MainSwitch || !drive.NeedsCatenary;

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
        var from = Position;
        var valve = Protection?.Brakes == true ? BrakeValvePosition.Emergency : Controls.BrakeValve;
        Air.Use(_pipe.Step(valve, Controls.ServiceBrake, Air.Pressure) * Length * AirSupply.PipeVolume);
        var directTarget = Math.Clamp(Controls.DirectBrake, 0, 1) * Distributor.MaxCylinderPressure;
        var directRate = Distributor.MaxCylinderPressure / 1.5 * TimeStep;
        _directPressure += Math.Clamp(directTarget - _directPressure, -directRate, directRate);
        UpdateDriveForces();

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
            if (definition.Drive is not null)
            {
                if (vehicle.DriveForce > 0) traction = vehicle.DriveForce * Controls.Reverser;
                if (vehicle.DriveForce < 0) dynamicBrake = -vehicle.DriveForce * Math.Min(1, Math.Abs(Speed) / DynamicBrakeFadeSpeed);
            }

            // Air brake. On powered vehicles the electric brake replaces as much of it as it can.
            var automatic = vehicle.Distributor.CylinderPressure / Distributor.MaxCylinderPressure * vehicle.FullBrakeForce;
            var friction = Math.Max(0, automatic - dynamicBrake);
            var cylinder = friction / vehicle.FullBrakeForce * Distributor.MaxCylinderPressure;
            if (ReferenceEquals(vehicle, Leader))
            {
                friction = Math.Max(friction, _directPressure / Distributor.MaxCylinderPressure * vehicle.FullBrakeForce);
                cylinder = Math.Max(cylinder, _directPressure);
            }
            Air.Use(Math.Max(0, cylinder - vehicle.CylinderPressure) / Distributor.MaxCylinderPressure * AirSupply.CylinderAir);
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
        Protection?.Step(TimeStep, from);
        StepEquipment();
    }

    /// <summary>Doors, compressors, horns and wipers.</summary>
    private void StepEquipment()
    {
        if (Math.Abs(Speed) > DoorSpeed) Controls.ReleaseDoorsLeft = Controls.ReleaseDoorsRight = false;
        foreach (var vehicle in _vehicles)
        {
            Move(vehicle.DoorsLeft, Controls.ReleaseDoorsLeft);
            Move(vehicle.DoorsRight, Controls.ReleaseDoorsRight);
            var runs = Air.NeedsAir && Controls.Compressor && HasPower(vehicle);
            vehicle.CompressorSpeed = Math.Clamp(vehicle.CompressorSpeed + (runs ? TimeStep : -TimeStep) / CompressorStartTime, 0, 1);
            Air.Add(vehicle.CompressorSpeed * AirSupply.Delivery * TimeStep);
        }
        if (HornLowSounds) Air.Use(AirSupply.LowHornAir * TimeStep);
        if (HornHighSounds) Air.Use(AirSupply.HighHornAir * TimeStep);
        Wiper.Step(Controls.Wiper, TimeStep);

        void Move(DoorSide? doors, bool released)
        {
            var before = doors?.Motion;
            doors?.Step(released, Controls.OpenDoors, TimeStep);
            if (doors is { Motion: not 0 } && doors.Motion != before) Air.Use(AirSupply.DoorAir);
        }
    }

    /// <summary>Buffer stops: the train cannot leave the line.</summary>
    private void StopAtTrackEnds()
    {
        var limited = Math.Max(Math.Min(Position, _track.End), _track.Start + Length);
        if (limited == Position) return;
        Position = limited;
        SetSpeed(0);
    }

    /// <summary>Every drive follows the combined lever with its own ramp rate and force and power limits.</summary>
    private void UpdateDriveForces()
    {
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
        var free = TractionLock == TractionLock.None;
        foreach (var vehicle in _vehicles)
        {
            if (vehicle.Definition.Drive is not { } drive) continue;
            if (!IsSwitchedOn(drive))
            {
                vehicle.DriveForce = 0;
                continue;
            }
            var target = 0.0;
            if (lever > 0 && free && v < drive.MaxSpeed && HasSupply(vehicle))
                target = lever * drive.MaxTractiveForce;
            else if (lever < 0)
                target = lever * drive.MaxDynamicBrakeForce;

            var step = drive.ForceRampRate * TimeStep;
            var force = vehicle.DriveForce + Math.Clamp(target - vehicle.DriveForce, -step, step);

            // The power limit applies at once, not through the ramp.
            var speed = Math.Max(v, 0.1);
            vehicle.DriveForce = Math.Clamp(force,
                -Math.Min(drive.MaxDynamicBrakeForce, drive.MaxDynamicBrakePower / speed),
                Math.Min(drive.MaxTractiveForce, drive.MaxPower / speed));
        }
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
