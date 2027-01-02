using Weltgleis.Core.Physics;
using Weltgleis.Core.Simulation;

namespace Weltgleis.Core.Timetables;

/// <summary>How long a train needs from one stop to the next if it is driven as fast as it may.</summary>
public static class RunningTime
{
    private const double Step = 10;              // m
    private const double Braking = 0.5;          // m/s², what timetables of passenger trains count on (estimate)
    private const double WeakestBraking = 0.2;   // m/s², for trains with little braked weight (estimate)
    private const double SlowestSpeed = 3;       // m/s, a train that is too weak for the line still gets a time
    private const double UnknownLimit = 80 / 3.6; // m/s, where the map says nothing (estimate)

    /// <param name="limitAt">The speed limit in m/s at a place, 0 if it is unknown.</param>
    /// <param name="from">Where the front of the train stands at the beginning, and at the end.</param>
    public static double Between(ITrackProfile track, Func<double, double> limitAt, TrainSimulation train, double from, double to)
    {
        if (to <= from) return 0;
        var count = Math.Max(2, (int)Math.Ceiling((to - from) / Step));
        var step = (to - from) / count;
        var allowed = Allowed(limitAt, train, from, step, count);

        var speeds = new double[count + 1];
        for (var i = 0; i < count; i++)
        {
            var faster = speeds[i] * speeds[i] + 2 * step * Acceleration(track, train, from + i * step, speeds[i]);
            speeds[i + 1] = Math.Min(Math.Sqrt(Math.Max(faster, SlowestSpeed * SlowestSpeed)), allowed[i + 1]);
        }
        // Braked weights of about 100 % are usual for passenger trains. With less the train needs longer.
        var braking = Math.Clamp(Braking * train.BrakedWeightPercentage / 100, WeakestBraking, Braking);
        speeds[count] = 0;
        for (var i = count - 1; i >= 0; i--) speeds[i] = Math.Min(speeds[i], Math.Sqrt(speeds[i + 1] * speeds[i + 1] + 2 * step * braking));

        var time = 0.0;
        for (var i = 0; i < count; i++) time += 2 * step / (speeds[i] + speeds[i + 1]);
        return time;
    }

    /// <summary>The limit at each step. A higher one counts only when the whole train has reached it.</summary>
    private static double[] Allowed(Func<double, double> limitAt, TrainSimulation train, double from, double step, int count)
    {
        var fastest = Math.Min(train.MaxSpeed > 0 ? train.MaxSpeed : double.PositiveInfinity,
            train.Vehicles.Max(v => v.Definition.Drive?.MaxSpeed) ?? double.PositiveInfinity);
        var behind = (int)Math.Ceiling(train.Length / step);
        var limits = new double[behind + count + 1];
        var last = UnknownLimit;
        for (var i = 0; i < limits.Length; i++)
        {
            if (limitAt(from + (i - behind) * step) is > 0 and var limit) last = limit;
            limits[i] = Math.Min(last, fastest);
        }
        return [.. Enumerable.Range(0, count + 1).Select(i => limits.AsSpan(i, behind + 1).ToArray().Min())];
    }

    private static double Acceleration(ITrackProfile track, TrainSimulation train, double front, double speed)
    {
        var (force, inertia, middle) = (0.0, 0.0, front - train.Length / 2);
        var radius = track.CurveRadiusAt(middle);
        foreach (var vehicle in train.Vehicles)
        {
            var definition = vehicle.Definition;
            if (definition.Drive is { } drive && (!drive.NeedsCatenary || track.IsElectrifiedAt(front - vehicle.Offset)))
            {
                var grip = Adhesion.CurtiusKniffler(speed) * definition.AdhesionUtilisation * definition.Mass * Resistance.Gravity;
                force += Math.Min(Math.Min(drive.MaxTractiveForce, drive.MaxPower / Math.Max(speed, 0.1)), grip);
            }
            force -= Resistance.Running(definition.Resistance, speed) + Resistance.Curve(definition.Mass, radius);
            inertia += definition.Mass * definition.RotatingMassFactor;
        }
        return (force - train.Mass * Resistance.Gravity * track.GradientAt(middle)) / inertia;
    }
}
