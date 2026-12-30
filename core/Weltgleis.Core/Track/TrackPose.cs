namespace Weltgleis.Core.Track;

/// <summary>A place on the track. Y is up. Heading 0 looks along -Z, positive headings turn left (radians).</summary>
public readonly record struct TrackPose(double X, double Y, double Z, double Heading, double Gradient);
