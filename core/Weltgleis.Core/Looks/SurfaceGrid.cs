namespace Weltgleis.Core.Looks;

/// <summary>
/// Metres east and north on a grid that covers the globe, for the patterns on the ground. A route has an origin of its own, so
/// its coordinates would move the pattern of the same platform on another route.
/// </summary>
public static class SurfaceGrid
{
    /// <summary>
    /// Metres after which all patterns repeat. Graphics cards count with few digits, so they only get what is left after
    /// whole periods are taken away; every texture must fit into one a whole number of times.
    /// </summary>
    public const double Period = 256;
    private const double EarthRadius = 6_371_000;

    /// <summary>Exact in double precision anywhere on Earth. Degrees.</summary>
    public static (double East, double North) At(double latitude, double longitude)
    {
        // The width of a degree of longitude is that of the nearest whole degree of latitude, so within one the grid is square to
        // less than one percent. There is a seam every 111 km, half way between two degrees.
        var parallel = Math.Round(latitude) * Math.PI / 180;
        return (longitude * Math.PI / 180 * Math.Cos(parallel) * EarthRadius, latitude * Math.PI / 180 * EarthRadius);
    }

    /// <summary>The way back from <see cref="At"/>.</summary>
    public static (double Latitude, double Longitude) ToGeo(double east, double north)
    {
        var latitude = north / EarthRadius * 180 / Math.PI;
        return (latitude, east / (Math.Cos(Math.Round(latitude) * Math.PI / 180) * EarthRadius) * 180 / Math.PI);
    }

    /// <summary>What to take away from the coordinates of a mesh so that small numbers are left.</summary>
    public static double WholePeriods(double metres) => Math.Floor(metres / Period) * Period;
}
