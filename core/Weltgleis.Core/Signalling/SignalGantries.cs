using Weltgleis.Core.Network;

namespace Weltgleis.Core.Signalling;

/// <summary>A signal on a gantry and the place on the beam where it hangs.</summary>
public readonly record struct HangingSignal(Signal Signal, Point At);

/// <summary>A beam across the tracks that carries signals, on one or two posts.</summary>
/// <param name="Rail">Height of the highest rail below it.</param>
/// <param name="From">Left end of the beam.</param>
/// <param name="To">Right end of the beam.</param>
/// <param name="Posts">Where the posts stand, clear of all tracks.</param>
public sealed record SignalGantry(IReadOnlyList<HangingSignal> Signals, double Rail, Point From, Point To, IReadOnlyList<Point> Posts);

/// <summary>
/// Finds the signals that need a gantry: those that hang above the track on the map, and those whose mast would stand
/// too close to the next track. Signals side by side share one. The distances are estimates.
/// </summary>
public static class SignalGantries
{
    /// <summary>Metres from the middle of a track that a mast needs, a little more than half the clearance gauge.</summary>
    public const double Room = 2.2;
    /// <summary>Metres that a signal hangs to the right of the middle of its track, clear of the overhead line.</summary>
    public const double Beside = 1.5;

    private const double PostRoom = 2.5;    // m from a post to the middle of any track
    private const double Along = 5;         // m along the track within which signals count as side by side
    private const double NextTrack = 9;     // m between tracks that share a gantry
    private const double SameLevel = 2;     // m of height
    private const double PostReach = 16;    // m from the outer signal within which a post has to find a place
    private const double Step = 0.25;       // m
    private const double Overhang = 0.6;    // m of beam beyond the last signal where there is no post

    public static IReadOnlyList<SignalGantry> Build(IReadOnlyList<Signal> signals, TrackGraph graph)
    {
        var index = new TrackIndex(graph);
        var tall = signals.Where(s => s.Overhead || !s.IsLow && !s.IsInTrack && (s.Main ?? s.Distant)?.Aspects is { Length: > 0 }).ToList();
        var (used, result) = (new HashSet<Signal>(), new List<SignalGantry>());
        foreach (var first in tall)
        {
            if (!NeedsGantry(first) || used.Contains(first)) continue;
            // From track to track, so that a wide row of signals becomes one gantry.
            var group = new List<Signal> { first };
            for (var i = 0; i < group.Count; i++)
                group.AddRange(tall.Where(s => !used.Contains(s) && !group.Contains(s) && SideBySide(first, group[i], s)).ToList());
            used.UnionWith(group);
            result.Add(Across(group, first.Forward, graph, index));
        }
        return result;
    }

    private static bool NeedsGantry(Signal signal) => signal.Overhead || Math.Abs(signal.Offset) < Room;

    private static bool SideBySide(Signal first, Signal last, Signal other)
    {
        var (forward, fromFirst, fromLast) = (first.Forward, other.At - first.At, other.At - last.At);
        return Math.Abs(Dot(forward, other.Forward)) > 0.97
            && Math.Abs(Dot(fromFirst, forward)) <= Along
            && Math.Abs(Dot(fromLast, Right(forward))) <= NextTrack
            && Math.Abs(other.Height - first.Height) <= SameLevel;
    }

    private static SignalGantry Across(List<Signal> group, Point forward, TrackGraph graph, TrackIndex index)
    {
        var right = Right(forward);
        var middle = group.Aggregate(new Point(0, 0), (sum, s) => sum + s.At) * (1.0 / group.Count);
        var rail = group.Max(s => s.Height);
        // Everything is measured across the tracks from here on.
        double Offset(Signal s) => Dot(s.At - middle, right) + Beside * Math.Sign(Dot(s.Forward, forward));
        var hanging = group.OrderBy(Offset).Select(s => new HangingSignal(s, middle + right * Offset(s))).ToList();
        var (left, far) = (Offset(hanging[0].Signal), Offset(hanging[^1].Signal));

        double? Post(double from, int side)
        {
            for (var d = 0.0; d <= PostReach; d += Step)
                if (IsFree(middle + right * (from + side * d), rail, graph, index)) return from + side * d;
            return null;
        }
        var posts = new List<double>();
        if (Post(left, -1) is { } onLeft) posts.Add(onLeft);
        if (Post(far, 1) is { } onRight) posts.Add(onRight);
        // A single signal hangs from an arm if a post is close enough.
        if (group.Count == 1 && posts.Count == 2 && posts.MinBy(p => Math.Abs(p - left)) is var near && Math.Abs(near - left) < NextTrack / 2)
            posts = [near];
        return new(hanging, rail, middle + right * posts.Append(left - Overhang).Min(), middle + right * posts.Append(far + Overhang).Max(),
            posts.Select(p => middle + right * p).ToList());
    }

    private static bool IsFree(Point at, double rail, TrackGraph graph, TrackIndex index) => index.Near(at, PostRoom + TrackGraph.Spacing).All(link =>
    {
        // A track in a tunnel below or on a bridge above is not in the way.
        if (Math.Abs(graph.Height(link.A) - rail) > 4) return true;
        var (from, d) = (at - graph[link.A], graph[link.B] - graph[link.A]);
        var t = Math.Clamp(Dot(from, d) / Math.Max(Dot(d, d), 1e-9), 0, 1);
        return (from - d * t).Length >= PostRoom;
    });

    private static double Dot(Point a, Point b) => a.X * b.X + a.Z * b.Z;
    private static Point Right(Point forward) => new(-forward.Z, forward.X);
}
