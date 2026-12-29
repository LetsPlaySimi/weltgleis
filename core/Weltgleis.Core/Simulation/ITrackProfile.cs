namespace Weltgleis.Core.Simulation;

/// <summary>The shape of the line under the train, by distance along it in metres.</summary>
public interface ITrackProfile
{
    /// <summary>Height gained per metre in the direction of increasing distance (0.01 = 10 per mille).</summary>
    double GradientAt(double distance);

    /// <summary>Curve radius in metres, infinite on straight track.</summary>
    double CurveRadiusAt(double distance);

    /// <summary>Whether there is a contact line for electric traction.</summary>
    bool IsElectrifiedAt(double distance) => true;

    /// <summary>Where the line begins and ends.</summary>
    double Start => double.NegativeInfinity;
    double End => double.PositiveInfinity;
}

/// <summary>A line with the same gradient and curvature everywhere.</summary>
public sealed record UniformTrack(double Gradient = 0, double CurveRadius = double.PositiveInfinity) : ITrackProfile
{
    public double GradientAt(double distance) => Gradient;
    public double CurveRadiusAt(double distance) => CurveRadius;
}
