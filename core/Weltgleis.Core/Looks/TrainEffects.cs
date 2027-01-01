using Weltgleis.Core.Simulation;

namespace Weltgleis.Core.Looks;

/// <summary>
/// How much dust and sparks one vehicle gives off at the moment, from 0 to 1 each. It follows from what the simulation knows about the
/// vehicle, and changes nothing about how it drives. All limits are estimates that only matter for the looks.
/// What depends on what was before has a class of its own: <see cref="EngineExhaust"/> and <see cref="PantographArcs"/>.
/// </summary>
/// <param name="BrakeDust">From blocks and discs that rub.</param>
/// <param name="WheelSparks">From wheels that spin or slide on the rail.</param>
/// <param name="Wake">How strongly the air behind and beside the train whirls up dust and leaves.</param>
public readonly record struct TrainEffects(double BrakeDust, double WheelSparks, double Wake)
{
    private const double FullCylinder = 3.8;    // bar in the brake cylinder at a full application
    private const double DustFrom = 3, DustFull = 25;      // m/s
    private const double SlipFrom = 0.8, SlipFull = 6;     // m/s between wheel and rail
    private const double WakeFrom = 8, WakeFull = 45;      // m/s

    /// <param name="speed">Of the train, in m/s.</param>
    public static TrainEffects Of(Vehicle vehicle, double speed)
    {
        var v = Math.Abs(speed);
        var braked = Math.Clamp(vehicle.CylinderPressure / FullCylinder, 0, 1);
        return new(
            BrakeDust: braked * Ramp(v, DustFrom, DustFull),
            WheelSparks: Ramp(Math.Abs(vehicle.WheelSpeed - speed), SlipFrom, SlipFull),
            Wake: Ramp(v, WakeFrom, WakeFull));
    }

    /// <summary>How hard the engines of a vehicle work, as a share of their greatest power.</summary>
    /// <param name="speed">Of the train, in m/s.</param>
    public static double LoadOf(Vehicle vehicle, double speed)
    {
        if (vehicle.Definition.Drive is not { } drive) return 0;
        var force = Math.Abs(vehicle.TractiveForce);
        // At a standstill there is force without power, but the engine works all the same.
        return Math.Clamp(Math.Max(force * Math.Abs(speed) / drive.MaxPower, 0.4 * force / drive.MaxTractiveForce), 0, 1);
    }

    /// <summary>What the motors take from the wire or the electric brake gives back to it, in W at the wheel.</summary>
    /// <param name="speed">Of the train, in m/s.</param>
    public static double WirePowerOf(Vehicle vehicle, double speed) => vehicle.Definition.Drive is { NeedsCatenary: true }
        ? (Math.Abs(vehicle.TractiveForce) + vehicle.DynamicBrakeForce) * Math.Abs(speed) : 0;

    private static double Ramp(double value, double from, double to) => Math.Clamp((value - from) / (to - from), 0, 1);
}
