using Weltgleis.Core.Network;

namespace Weltgleis.Core.Looks;

/// <summary>
/// Where the flat coordinates of a route lie on the globe, for everything that depends on the real place. Two routes through the
/// same town have different origins, but the same place gets the same answer from both.
/// </summary>
/// <param name="Latitude">Of the origin, in degrees, like the longitude.</param>
public sealed record GeoFrame(double Latitude, double Longitude)
{
    private const double EarthRadius = 6_371_000;

    public static GeoFrame Of(NetworkData network) => new(network.OriginLatitude, network.OriginLongitude);

    /// <summary>The same as Projection.ToGeo, which this library does not know.</summary>
    public (double Latitude, double Longitude) ToGeo(Point at) => (
        Latitude - at.Z / EarthRadius * 180 / Math.PI,
        Longitude + at.X / (EarthRadius * Math.Cos(Latitude * Math.PI / 180)) * 180 / Math.PI);

    /// <summary>The random numbers of a place.</summary>
    public Variation At(Point at)
    {
        var (latitude, longitude) = ToGeo(at);
        return Variation.At(latitude, longitude);
    }

    /// <summary>What a stretch of line is like away from the stations.</summary>
    public Surroundings AlongLine(Point at)
    {
        var (latitude, longitude) = ToGeo(at);
        return Condition.AlongLine(latitude, longitude);
    }

    /// <summary>Metres on the <see cref="SurfaceGrid"/>.</summary>
    public (double East, double North) Surface(Point at)
    {
        var (latitude, longitude) = ToGeo(at);
        return SurfaceGrid.At(latitude, longitude);
    }

    /// <summary>The place with these metres on the <see cref="SurfaceGrid"/>.</summary>
    public Point FromSurface(double east, double north)
    {
        var (latitude, longitude) = SurfaceGrid.ToGeo(east, north);
        return new((longitude - Longitude) * Math.PI / 180 * Math.Cos(Latitude * Math.PI / 180) * EarthRadius,
            -(latitude - Latitude) * Math.PI / 180 * EarthRadius);
    }
}
