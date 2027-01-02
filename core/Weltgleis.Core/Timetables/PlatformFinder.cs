using Weltgleis.Core.Network;
using Weltgleis.Core.Terrain;
using Weltgleis.Core.Track;

namespace Weltgleis.Core.Timetables;

/// <summary>On which sides of a train there is a platform, as seen in the direction of travel.</summary>
[Flags]
public enum PlatformSides { None = 0, Left = 1, Right = 2, Both = 3 }

/// <summary>A platform beside the line. From and To are distances along it.</summary>
public readonly record struct PlatformPlace(double From, double To, PlatformSides Sides)
{
    public double Middle => (From + To) / 2;
}

/// <summary>Finds the platforms at which a train on a line stands.</summary>
public static class PlatformFinder
{
    private const double Reach = 300, Step = 10; // m to each side of the station, and between two looks
    private const double Gap = 40;               // m without an edge that still belong to the same platform
    private const double Slack = 0.6;            // m, how far an edge may be from where it should be

    /// <summary>The platform that is nearest to a place on the line, or null if there is none.</summary>
    public static PlatformPlace? Near(IEnumerable<PlatformPiece> platforms, RouteLine line, double distance)
    {
        var middle = line.PoseAt(distance);
        var edges = platforms.SelectMany(Edges)
            .Where(e => (e.A - new Point(middle.X, middle.Z)).Length < Reach * 1.5 || (e.B - new Point(middle.X, middle.Z)).Length < Reach * 1.5).ToList();
        PlatformPlace? best = null, current = null;
        for (var at = Math.Max(line.Start, distance - Reach); at <= Math.Min(line.End, distance + Reach); at += Step)
        {
            var sides = SidesAt(edges, line.PoseAt(at));
            if (sides == PlatformSides.None) continue;
            current = current is { } c && at - c.To <= Gap ? new(c.From, at, c.Sides | sides) : new(at, at, sides);
            if (best is not { } b || b.From == current.Value.From || Away(current.Value) < Away(b)) best = current;
        }
        return best is { } found && found.To > found.From ? found : null;

        double Away(PlatformPlace p) => distance < p.From ? p.From - distance : Math.Max(0, distance - p.To);
    }

    private static IEnumerable<(Point A, Point B)> Edges(PlatformPiece piece)
    {
        for (var i = 1; i < piece.Cuts.Count; i++)
        {
            var (a, b) = (piece.Cuts[i - 1], piece.Cuts[i]);
            if (a.LeftTrack && b.LeftTrack) yield return (a.Left, b.Left);
            if (a.RightTrack && b.RightTrack) yield return (a.Right, b.Right);
        }
    }

    private static PlatformSides SidesAt(List<(Point A, Point B)> edges, TrackPose pose)
    {
        var (ahead, right) = (new Point(-Math.Sin(pose.Heading), -Math.Cos(pose.Heading)), new Point(Math.Cos(pose.Heading), -Math.Sin(pose.Heading)));
        var sides = PlatformSides.None;
        foreach (var (a, b) in edges)
        {
            // Where the edge crosses the line at right angles to the track.
            var (from, to) = (Along(a), Along(b));
            if (from * to > 0 || from == to) continue;
            var across = Across(a) + (Across(b) - Across(a)) * from / (from - to);
            if (Math.Abs(Math.Abs(across) - PlatformLayout.EdgeDistance) > Slack) continue;
            sides |= across > 0 ? PlatformSides.Right : PlatformSides.Left;
        }
        return sides;

        double Along(Point p) => (p.X - pose.X) * ahead.X + (p.Z - pose.Z) * ahead.Z;
        double Across(Point p) => (p.X - pose.X) * right.X + (p.Z - pose.Z) * right.Z;
    }
}
