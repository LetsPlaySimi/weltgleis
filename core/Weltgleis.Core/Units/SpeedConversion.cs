namespace Weltgleis.Core.Units;

/// <summary>
/// Conversion between the unit used inside the simulation (m/s) and the unit shown to drivers (km/h).
/// </summary>
public static class SpeedConversion
{
    private const double KilometresPerHourPerMetrePerSecond = 3.6;

    public static double ToKilometresPerHour(double metresPerSecond) =>
        metresPerSecond * KilometresPerHourPerMetrePerSecond;

    public static double ToMetresPerSecond(double kilometresPerHour) =>
        kilometresPerHour / KilometresPerHourPerMetrePerSecond;
}
