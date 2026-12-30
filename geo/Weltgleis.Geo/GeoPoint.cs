namespace Weltgleis.Geo;

/// <summary>A place on the earth in degrees (WGS84).</summary>
public readonly record struct GeoPoint(double Latitude, double Longitude)
{
    private const double EarthRadius = 6_371_000;

    /// <summary>Great circle distance in metres.</summary>
    public double DistanceTo(GeoPoint other)
    {
        var (a, b) = (Latitude * Math.PI / 180, other.Latitude * Math.PI / 180);
        var (dLat, dLon) = ((b - a) / 2, (other.Longitude - Longitude) * Math.PI / 360);
        var h = Math.Pow(Math.Sin(dLat), 2) + Math.Cos(a) * Math.Cos(b) * Math.Pow(Math.Sin(dLon), 2);
        return 2 * EarthRadius * Math.Asin(Math.Min(1, Math.Sqrt(h)));
    }
}

/// <summary>A rectangle of degrees that does not cross the date line.</summary>
public readonly record struct GeoBox(double South, double West, double North, double East)
{
    private const double MetresPerDegree = 111_195;

    public bool Contains(GeoPoint p) =>
        p.Latitude >= South && p.Latitude <= North && p.Longitude >= West && p.Longitude <= East;

    /// <summary>The smallest box around some places, widened by a margin in metres.</summary>
    public static GeoBox Around(IEnumerable<GeoPoint> places, double margin)
    {
        var list = places.ToList();
        var (south, north) = (list.Min(p => p.Latitude), list.Max(p => p.Latitude));
        var up = margin / MetresPerDegree;
        var across = up / Math.Max(0.05, Math.Cos(Math.Max(Math.Abs(south), Math.Abs(north)) * Math.PI / 180));
        return new GeoBox(Math.Max(-90, south - up), Math.Max(-180, list.Min(p => p.Longitude) - across),
            Math.Min(90, north + up), Math.Min(180, list.Max(p => p.Longitude) + across));
    }
}

/// <summary>The projection of web maps. The world is a square from (0, 0) in the north-west to (1, 1).</summary>
public static class WebMercator
{
    public const double MaxLatitude = 85.0511;

    public static (double X, double Y) FromGeo(GeoPoint p)
    {
        var latitude = Math.Clamp(p.Latitude, -MaxLatitude, MaxLatitude) * Math.PI / 180;
        return ((p.Longitude + 180) / 360, (1 - Math.Asinh(Math.Tan(latitude)) / Math.PI) / 2);
    }

    public static GeoPoint ToGeo(double x, double y) =>
        new(Math.Atan(Math.Sinh(Math.PI * (1 - 2 * y))) * 180 / Math.PI, x * 360 - 180);
}
