using Weltgleis.Core.Vehicles;

namespace Weltgleis.Core.Physics;

public static class Resistance
{
    public const double Gravity = 9.80665;

    /// <summary>Rolling, bearing and air resistance in newtons.</summary>
    public static double Running(RunningResistance r, double speed)
    {
        var v = Math.Abs(speed);
        return r.A + r.B * v + r.C * v * v;
    }

    /// <summary>
    /// Curve resistance after Röckl for standard gauge in newtons:
    /// 650 / (R - 55) per mille of the weight from 300 m radius, 500 / (R - 30) below.
    /// </summary>
    public static double Curve(double mass, double radius)
    {
        var r = Math.Abs(radius);
        if (double.IsInfinity(r)) return 0;
        var permille = r >= 300 ? 650 / (r - 55) : 500 / (Math.Max(r, 100) - 30);
        return mass * Gravity * permille / 1000;
    }
}
