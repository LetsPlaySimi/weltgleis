namespace Weltgleis.Geo;

/// <summary>
/// WGS84 latitude and longitude to UTM zone 32N and above (Krüger series). The difference between WGS84 and
/// the European ETRS89 of the height data is well below a metre.
/// </summary>
public static class Utm
{
    private const double A = 6_378_137, F = 1 / 298.257223563, Scale = 0.9996, FalseEasting = 500_000;

    public static (double East, double North) FromLatLon(double latitude, double longitude, int zone = 32)
    {
        var n = F / (2 - F);
        var radius = A / (1 + n) * (1 + n * n / 4 + n * n * n * n / 64);
        double[] alpha =
        [
            n / 2 - 2 * n * n / 3 + 5 * n * n * n / 16,
            13 * n * n / 48 - 3 * n * n * n / 5,
            61 * n * n * n / 240,
        ];

        var phi = latitude * Math.PI / 180;
        var lambda = (longitude - (zone * 6 - 183)) * Math.PI / 180;
        var e = 2 * Math.Sqrt(n) / (1 + n);
        var t = Math.Sinh(Math.Atanh(Math.Sin(phi)) - e * Math.Atanh(e * Math.Sin(phi)));
        var xi = Math.Atan2(t, Math.Cos(lambda));
        var eta = Math.Atanh(Math.Sin(lambda) / Math.Sqrt(1 + t * t));

        var (east, north) = (eta, xi);
        for (var j = 1; j <= alpha.Length; j++)
        {
            east += alpha[j - 1] * Math.Cos(2 * j * xi) * Math.Sinh(2 * j * eta);
            north += alpha[j - 1] * Math.Sin(2 * j * xi) * Math.Cosh(2 * j * eta);
        }
        return (FalseEasting + Scale * radius * east, Scale * radius * north);
    }
}
