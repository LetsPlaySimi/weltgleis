using Weltgleis.Core.Network;

namespace Weltgleis.Geo;

/// <summary>
/// The flat coordinates of a route: metres east (X) and south (Z) of its origin. Good enough for a few tens of
/// kilometres; 20 km north or south of the origin, distances from east to west are off by about 0.4 % at 51° latitude.
/// </summary>
public static class Projection
{
    private const double EarthRadius = 6_371_000;

    public static Point ToLocal(double originLatitude, double originLongitude, GeoPoint place) => new(
        (place.Longitude - originLongitude) * Math.PI / 180 * Math.Cos(originLatitude * Math.PI / 180) * EarthRadius,
        -(place.Latitude - originLatitude) * Math.PI / 180 * EarthRadius);

    public static GeoPoint ToGeo(double originLatitude, double originLongitude, Point point) => new(
        originLatitude - point.Z / EarthRadius * 180 / Math.PI,
        originLongitude + point.X / (EarthRadius * Math.Cos(originLatitude * Math.PI / 180)) * 180 / Math.PI);
}
