namespace Weltgleis.Geo;

/// <summary>A terrain model that can be asked for the height of the ground.</summary>
public interface IElevation
{
    /// <summary>How the source must be credited.</summary>
    string Attribution { get; }

    /// <summary>Metres between two heights of the model.</summary>
    double Spacing { get; }

    /// <summary>Metres above sea level at a WGS84 position, or null where there is no data.</summary>
    double? Height(double latitude, double longitude);
}

/// <summary>Several terrain models of the same kind, for example of neighbouring states. The first that knows wins.</summary>
public sealed class CombinedElevation(IReadOnlyList<IElevation> parts) : IElevation
{
    public string Attribution => string.Join("; ", parts.Select(p => p.Attribution));
    public double Spacing => parts.Max(p => p.Spacing);
    public double? Height(double latitude, double longitude) =>
        parts.Select(p => p.Height(latitude, longitude)).FirstOrDefault(h => h is not null);
}
