using Weltgleis.Core.Simulation;

namespace Weltgleis.Core.Track;

/// <summary>A piece of track with constant gradient and curvature. Radius: positive turns left, negative right.</summary>
public sealed record Segment(double Length, double Gradient = 0, double Radius = double.PositiveInfinity)
{
    public double Curvature => double.IsInfinity(Radius) ? 0 : 1 / Radius;
}

/// <summary>A place on the track. Y is up. Heading 0 looks along -Z, positive headings turn left (radians).</summary>
public readonly record struct TrackPose(double X, double Y, double Z, double Heading, double Gradient);

/// <summary>One path of consecutive segments, starting at a given distance and pose.</summary>
public sealed class TrackPath
{
    private readonly List<(double From, Segment Segment, TrackPose Start)> _pieces = [];

    public TrackPath(double from, TrackPose start, IEnumerable<Segment> segments)
    {
        From = from;
        var pose = start;
        var distance = from;
        foreach (var segment in segments)
        {
            _pieces.Add((distance, segment, pose));
            pose = Move(pose, segment, segment.Length);
            distance += segment.Length;
        }
        if (_pieces.Count == 0) throw new ArgumentException("A path needs at least one segment.");
        To = distance;
        End = pose;
    }

    public double From { get; }
    public double To { get; }
    public TrackPose End { get; }

    public Segment SegmentAt(double distance) => _pieces[Index(distance)].Segment;

    public TrackPose PoseAt(double distance)
    {
        var (from, segment, start) = _pieces[Index(distance)];
        return Move(start, segment, distance - from);
    }

    private int Index(double distance)
    {
        var i = _pieces.Count - 1;
        while (i > 0 && distance < _pieces[i].From) i--;
        return i;
    }

    private static TrackPose Move(TrackPose p, Segment segment, double length)
    {
        var k = segment.Curvature;
        var heading = p.Heading + k * length;
        var (x, z) = k == 0
            ? (p.X - Math.Sin(p.Heading) * length, p.Z - Math.Cos(p.Heading) * length)
            : (p.X + (Math.Cos(heading) - Math.Cos(p.Heading)) / k, p.Z - (Math.Sin(heading) - Math.Sin(p.Heading)) / k);
        return new TrackPose(x, p.Y + segment.Gradient * length, z, heading, segment.Gradient);
    }
}

/// <summary>A line with one switch: a common path, then a straight-on and a diverging path.</summary>
public sealed class TrackLayout : ITrackProfile
{
    private const double SwitchLockDistance = 5;

    public TrackLayout(IEnumerable<Segment> common, IEnumerable<Segment> main, IEnumerable<Segment> diverging)
    {
        Common = new TrackPath(0, default, common);
        Main = new TrackPath(Common.To, Common.End, main);
        Diverging = new TrackPath(Common.To, Common.End, diverging);
    }

    public TrackPath Common { get; }
    public TrackPath Main { get; }
    public TrackPath Diverging { get; }
    public double SwitchPosition => Common.To;
    public bool SwitchDiverging { get; private set; }

    public double Start => 0;
    public double End => Branch.To;

    private TrackPath Branch => SwitchDiverging ? Diverging : Main;

    private TrackPath PathAt(double distance) => distance < SwitchPosition ? Common : Branch;

    /// <summary>The switch can only be thrown while the whole train is in front of it.</summary>
    public bool CanSwitch(double trainFront) => trainFront < SwitchPosition - SwitchLockDistance;

    public bool TrySetSwitch(bool diverging, double trainFront)
    {
        if (!CanSwitch(trainFront)) return false;
        SwitchDiverging = diverging;
        return true;
    }

    public TrackPose PoseAt(double distance) => PathAt(distance).PoseAt(distance);
    public double GradientAt(double distance) => PathAt(distance).SegmentAt(distance).Gradient;
    public double CurveRadiusAt(double distance) => Math.Abs(PathAt(distance).SegmentAt(distance).Radius);

    /// <summary>The hand-built line for testing: straight, curve, climb, switch, descent.</summary>
    public static TrackLayout TestTrack() => new(
        [new(300), new(400, Radius: 500), new(500, 0.025), new(200)],
        [new(600), new(500, -0.025), new(300)],
        [new(120, Radius: 300), new(120, Radius: -300), new(400)]);
}
