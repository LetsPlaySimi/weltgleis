namespace Weltgleis.Core.Braking;

/// <summary>
/// The distributor valve of one vehicle: turns a pressure drop in the brake pipe into brake cylinder
/// pressure, with the filling and release times of its brake position. Graduated release is possible.
/// The supply reservoir is assumed never to run empty.
/// </summary>
public sealed class Distributor
{
    public const double MaxCylinderPressure = 3.8; // bar
    private const double Insensitivity = 0.2;      // bar of pipe drop that has no effect

    public double CylinderPressure { get; private set; }

    /// <summary>Seconds to reach 95 % of full pressure (UIC: P 3-5 s, G 18-30 s).</summary>
    public static double FillTime(BrakeMode mode) => mode == BrakeMode.G ? 24 : 4;

    /// <summary>Seconds to release from full pressure (UIC: P 15-20 s, G 45-60 s).</summary>
    public static double ReleaseTime(BrakeMode mode) => mode == BrakeMode.G ? 52 : 17.5;

    public void Step(double pipePressure, BrakeMode mode, double step)
    {
        var drop = BrakePipe.RunningPressure - pipePressure;
        var target = drop < Insensitivity
            ? 0
            : MaxCylinderPressure * Math.Min(1, drop / BrakePipe.FullServiceReduction);
        var fill = 0.95 * MaxCylinderPressure / FillTime(mode);
        var release = MaxCylinderPressure / ReleaseTime(mode);
        CylinderPressure = CylinderPressure < target
            ? Math.Min(target, CylinderPressure + fill * step)
            : Math.Max(target, CylinderPressure - release * step);
    }
}
