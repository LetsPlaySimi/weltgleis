using Weltgleis.Core.Braking;
using Weltgleis.Core.Physics;
using Weltgleis.Core.Units;
using Weltgleis.Core.Variables;

namespace Weltgleis.Core.Simulation;

/// <summary>Publishes a train in the variable registry. New controls and values are added here.</summary>
public static class TrainVariables
{
    public static void Register(VariableRegistry registry, TrainSimulation train)
    {
        var controls = train.Controls;
        var (loco, cab) = (train.Motor, train.Leader);

        void Read(string name, string unit, Func<double> read) =>
            registry.Add(new Variable(name, VariableKind.Number, unit, read));
        void Flag(string name, Func<bool> read, Action<bool>? write = null) =>
            registry.Add(new Variable(name, VariableKind.Switch, "", () => read() ? 1 : 0,
                write is null ? null : v => write(v != 0), 0, 1));

        registry.Add(new Variable("cab.combined_lever", VariableKind.Number, "", () => controls.CombinedLever,
            v => controls.CombinedLever = v, -1, 1));
        registry.Add(new Variable("cab.brake_valve.position", VariableKind.Integer, "", () => (int)controls.BrakeValve,
            v => controls.BrakeValve = (BrakeValvePosition)(int)v, 0, (int)BrakeValvePosition.Emergency));
        registry.Add(new Variable("cab.brake_valve.service", VariableKind.Number, "", () => controls.ServiceBrake,
            v => controls.ServiceBrake = v, 0, 1));
        registry.Add(new Variable("cab.brake_lever", VariableKind.Number, "", () => controls.BrakeLever,
            v => controls.BrakeLever = v, DriverControls.LeverFill, DriverControls.LeverEmergency));
        registry.Add(new Variable("cab.direct_brake", VariableKind.Number, "", () => controls.DirectBrake,
            v => controls.DirectBrake = v, 0, 1));
        Flag("cab.parking_brake", () => controls.ParkingBrake, v => controls.ParkingBrake = v);
        Flag("cab.sander", () => controls.Sander, v => controls.Sander = v);
        bool IsSlow() => Math.Abs(train.Speed) <= DriverControls.LockSpeed;
        registry.Add(new Variable("cab.reverser", VariableKind.Integer, "", () => controls.Reverser,
            v => controls.Reverser = (int)v, -1, 1, () => IsSlow() && controls.Key == DriverKey.On));
        // As in a real cab, the key is held while a direction is chosen.
        registry.Add(new Variable("cab.key", VariableKind.Integer, "", () => (int)controls.Key,
            v => controls.Key = (DriverKey)(int)v, 0, (int)DriverKey.On, () => IsSlow() && controls.Reverser == 0));
        registry.Add(new Variable("cab.afb.speed_kmh", VariableKind.Number, "km/h",
            () => SpeedConversion.ToKilometresPerHour(controls.AfbSpeed),
            v => controls.AfbSpeed = SpeedConversion.ToMetresPerSecond(v), 0, 230));
        registry.Add(new Variable("world.rail_condition", VariableKind.Integer, "", () => (int)train.RailCondition,
            v => train.RailCondition = (RailCondition)(int)v, 0, (int)RailCondition.Leaves));

        Read("train.position", "m", () => train.Position);
        Read("train.acceleration", "m/s2", () => train.Acceleration);
        Read("train.mass", "kg", () => train.Mass);
        Read("train.length", "m", () => train.Length);
        Read("train.traction_force", "N", () => Math.Abs(train.TractiveForce));
        Read("train.dynamic_brake_force", "N", () => train.DynamicBrakeForce);
        Read("train.traction_force_max", "N", () => train.MaxTractiveForce);
        Read("train.dynamic_brake_force_max", "N", () => train.MaxDynamicBrakeForce);
        Read("train.max_speed_kmh", "km/h", () => SpeedConversion.ToKilometresPerHour(train.MaxSpeed));
        Read("loco.speed_kmh", "km/h", () => Math.Abs(SpeedConversion.ToKilometresPerHour(train.Speed)));
        Read("loco.wheel_speed_kmh", "km/h", () => Math.Abs(SpeedConversion.ToKilometresPerHour(loco.WheelSpeed)));
        Read("loco.traction_force", "N", () => Math.Abs(loco.TractiveForce));
        Read("loco.dynamic_brake_force", "N", () => loco.DynamicBrakeForce);
        Read("loco.brake.pipe_pressure", "bar", () => cab.PipePressure);
        Read("loco.brake.cylinder_pressure", "bar", () => cab.CylinderPressure);
        Flag("loco.wheel_slip", () => train.Vehicles.Any(v => v.IsSlipping && v.Definition.Drive is not null));
        registry.Add(new Variable("loco.traction_lock", VariableKind.Integer, "", () => (int)train.TractionLock));
    }
}
