using Weltgleis.Core.Network;

namespace Weltgleis.Core.Terrain;

/// <summary>A cut through a platform at right angles to it. Heights are those of the rails beside each edge.</summary>
/// <param name="LeftTrack">Whether trains stop at the left edge.</param>
public readonly record struct PlatformCut(Point Left, Point Right, double LeftHeight, double RightHeight, bool LeftTrack, bool RightTrack)
{
    public Point Middle => (Left + Right) * 0.5;
    public double Width => (Right - Left).Length;
}

/// <summary>A stretch of platform that follows the tracks. Several can belong to one platform on the map.</summary>
/// <param name="Covered">For each cut, whether it is under a roof.</param>
public sealed record PlatformPiece(Platform Platform, IReadOnlyList<PlatformCut> Cuts, IReadOnlyList<bool> Covered);

/// <summary>A place under the roof of a platform. The height is that of the rails, as for the cuts.</summary>
public readonly record struct RoofedPlace(Platform Platform, Point At, double Rail);

/// <summary>
/// Fits platforms to the tracks as the game lays them: the edges are moved to the same distance from the track
/// everywhere, and the heights come from the rails.
/// </summary>
public static class PlatformLayout
{
    /// <summary>
    /// Metres from the middle of the track to the edge. Estimate: the vehicles are 2.9 m wide, and this leaves a gap of
    /// a quarter of a metre.
    /// </summary>
    public const double EdgeDistance = 1.7;
    private const double Snap = 1.8;      // m, a gap up to this much wider than it should be is closed
    private const double Reach = 20;      // m to the next track, further away it is not a platform for trains
    private const double Narrowest = 1.2; // m

    public static IReadOnlyList<PlatformPiece> Build(IEnumerable<Platform> platforms, TrackGraph graph)
    {
        var index = new TrackIndex(graph);
        var result = new List<PlatformPiece>();
        foreach (var platform in platforms)
        {
            var (cuts, covered) = (new List<PlatformCut>(), new List<bool>());
            void Finish()
            {
                if (cuts.Count > 1) result.Add(new(platform, cuts, covered));
                (cuts, covered) = ([], []);
            }
            for (var i = 0; i < platform.Left.Count; i++)
            {
                if (Fit(platform.Left[i], platform.Right[i], graph, index) is not { } cut)
                {
                    Finish();
                    continue;
                }
                cuts.Add(cut);
                var share = (double)i / Math.Max(1, platform.Left.Count - 1);
                covered.Add(platform.RoofTo > platform.RoofFrom && share >= platform.RoofFrom - 1e-6 && share <= platform.RoofTo + 1e-6);
            }
            Finish();
        }
        return result;
    }

    /// <summary>
    /// The place under a roof for something that stands on a platform, or null if there is no platform or no roof there.
    /// </summary>
    /// <param name="fromEdge">Metres that it has to stay away from both edges. On narrow platforms it is in the middle.</param>
    public static RoofedPlace? UnderRoof(IEnumerable<PlatformPiece> pieces, Point at, double fromEdge)
    {
        foreach (var piece in pieces)
            for (var i = 1; i < piece.Cuts.Count; i++)
            {
                if (!piece.Covered[i - 1] || !piece.Covered[i]) continue;
                var (a, b) = (piece.Cuts[i - 1], piece.Cuts[i]);
                var (along, from) = (b.Middle - a.Middle, at - a.Middle);
                var length = Math.Max(along.Length, 1e-9);
                var share = (from.X * along.X + from.Z * along.Z) / (length * length);
                if (share is < 0 or > 1) continue;
                // The cut through the place itself.
                var (left, right) = (a.Left + (b.Left - a.Left) * share, a.Right + (b.Right - a.Right) * share);
                var across = right - left;
                var width = Math.Max(across.Length, 1e-9);
                var offset = ((at - left).X * across.X + (at - left).Z * across.Z) / width;
                if (offset < 0 || offset > width) continue;
                var inside = width < 2 * fromEdge ? 0.5 : Math.Clamp(offset, fromEdge, width - fromEdge) / width;
                double Height(PlatformCut c) => c.LeftHeight + (c.RightHeight - c.LeftHeight) * inside;
                return new(piece.Platform, left + across * inside, Height(a) + (Height(b) - Height(a)) * share);
            }
        return null;
    }

    private static PlatformCut? Fit(Point left, Point right, TrackGraph graph, TrackIndex index)
    {
        var across = right - left;
        var width = across.Length;
        if (width < 0.1) return null;
        across *= 1 / width;
        var middle = (left + right) * 0.5;
        var (from, to) = (-width / 2, width / 2);

        double Height(CrossingTrack t) => graph.Height(t.A) + (graph.Height(t.B) - graph.Height(t.A)) * t.Fraction;
        // CrossSection counts offsets to the right of a direction, here that is from the left edge to the right one.
        var tracks = index.CrossSection(middle, new Point(across.Z, -across.X), Reach)
            .Where(t => !graph.Way(t.A, t.B).Tunnel).ToList();
        if (tracks.Count == 0) return null;
        var (before, after) = (tracks.Where(t => t.Offset <= 0).Select(t => (CrossingTrack?)t).LastOrDefault(),
            tracks.Where(t => t.Offset > 0).Select(t => (CrossingTrack?)t).FirstOrDefault());

        var (leftTrack, rightTrack) = (false, false);
        if (before is { } l && from < l.Offset + EdgeDistance + Snap) (from, leftTrack) = (l.Offset + EdgeDistance, true);
        if (after is { } r && to > r.Offset - EdgeDistance - Snap) (to, rightTrack) = (r.Offset - EdgeDistance, true);
        if (to - from < Narrowest) return null;

        var nearest = tracks.MinBy(t => Math.Min(Math.Abs(t.Offset - from), Math.Abs(t.Offset - to)));
        // Beside a single track the platform is level. Between two of different height it slopes from one to the other.
        var leftHeight = leftTrack ? Height(before!.Value) : rightTrack ? Height(after!.Value) : Height(nearest);
        var rightHeight = rightTrack ? Height(after!.Value) : leftHeight;
        return new(middle + across * from, middle + across * to, leftHeight, rightHeight, leftTrack, rightTrack);
    }
}
