using Weltgleis.Core.Simulation;

namespace Weltgleis.Core.Looks;

/// <summary>
/// How much smoke, dust and sparks one vehicle gives off at the moment, from 0 to 1 each. It follows from what the simulation knows about the
/// vehicle, and changes nothing about how it drives. All limits are estimates that only matter for the looks.
/// </summary>
/// <param name="Exhaust">Smoke of a diesel engine. It is never quite 0 while the engine runs.</param>
/// <param name="BrakeDust">From blocks and discs that rub.</param>
/// <param name="WheelSparks">From wheels that spin or slide on the rail.</param>
/// <param name="ContactSparks">Between the pantograph and the wire.</param>
/// <param name="Wake">How strongly the air behind and beside the train whirls up dust and leaves.</param>
public readonly record struct TrainEffects(double Exhaust, double BrakeDust, double WheelSparks, double ContactSparks, double Wake)
{
    private const double Idle = 0.08;           // share of the smoke at full power that an idling engine makes
    private const double FullCylinder = 3.8;    // bar in the brake cylinder at a full application
    private const double DustFrom = 3, DustFull = 25;      // m/s
    private const double SlipFrom = 0.8, SlipFull = 6;     // m/s between wheel and rail
    private const double SparksFrom = 200e3, SparksFull = 6e6; // W through the pantograph
    private const double WakeFrom = 8, WakeFull = 45;      // m/s

    /// <param name="speed">Of the train, in m/s.</param>
    /// <param name="electrified">Whether there is a wire above the vehicle.</param>
    /// <param name="running">Whether the engines of diesel locomotives run.</param>
    public static TrainEffects Of(Vehicle vehicle, double speed, bool electrified, bool running)
    {
        var v = Math.Abs(speed);
        var drive = vehicle.Definition.Drive;
        // At a standstill there is force without power, but the engine works all the same.
        var power = Math.Max(Math.Abs(vehicle.TractiveForce) * v, 0.0);
        var effort = drive is null ? 0 : Math.Max(power / drive.MaxPower, 0.4 * Math.Abs(vehicle.TractiveForce) / drive.MaxTractiveForce);
        var electric = drive is { NeedsCatenary: true };
        var braked = Math.Clamp(vehicle.CylinderPressure / FullCylinder, 0, 1);
        return new(
            Exhaust: drive is { NeedsCatenary: false } && running ? Math.Clamp(Idle + (1 - Idle) * effort, 0, 1) : 0,
            BrakeDust: braked * Ramp(v, DustFrom, DustFull),
            WheelSparks: Ramp(Math.Abs(vehicle.WheelSpeed - speed), SlipFrom, SlipFull),
            ContactSparks: electric && electrified && v > 1 ? Ramp(power + vehicle.DynamicBrakeForce * v, SparksFrom, SparksFull) : 0,
            Wake: Ramp(v, WakeFrom, WakeFull));
    }

    private static double Ramp(double value, double from, double to) => Math.Clamp((value - from) / (to - from), 0, 1);
}
