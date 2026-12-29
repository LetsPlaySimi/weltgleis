namespace Weltgleis.Core.Network;

/// <summary>
/// One end of a piece of tunnel: where the track is, which way is right, and on which sides the bore is shared
/// with a track running alongside. SharedRight and SharedLeft are the distance to the middle between the two.
/// </summary>
public readonly record struct TunnelEnd(Point At, double Height, Point Right, double? SharedRight, double? SharedLeft);

public readonly record struct TunnelPiece(TunnelEnd A, TunnelEnd B);

/// <param name="Mouth">The track at the portal.</param>
/// <param name="Into">Unit vector from the portal into the tunnel.</param>
public readonly record struct TunnelPortal(TunnelEnd Mouth, Point Into);

public sealed record TunnelLayout(IReadOnlyList<TunnelPiece> Pieces, IReadOnlyList<TunnelPortal> Portals);

/// <summary>Works out the shape of the tunnels of a network.</summary>
public static class Tunnels
{
    private const double SharedUpTo = 6.5;   // m between track centres that run through one bore
    private const double SharedHeight = 2;   // m of height difference at most for that

    public static TunnelLayout Build(TrackGraph graph)
    {
        var index = new TrackIndex(graph);
        var pieces = new List<TunnelPiece>();
        var portals = new List<TunnelPortal>();

        Point Unit(Point v) => v * (1 / Math.Max(v.Length, 1e-9));
        Point RightOf(int a, int b)
        {
            var forward = Unit(graph[b] - graph[a]);
            return new Point(-forward.Z, forward.X);
        }

        // At a joint both pieces use the same direction across, so that they meet without a gap in curves.
        Point Across(int point, Point wanted)
        {
            var sum = new Point(0, 0);
            foreach (var next in graph.Neighbours(point))
            {
                if (!graph.Way(point, next).Tunnel) continue;
                var right = RightOf(point, next);
                sum += right.X * wanted.X + right.Z * wanted.Z < 0 ? right * -1 : right;
            }
            return Unit(sum);
        }

        TunnelEnd End(int point, Point wanted)
        {
            var right = Across(point, wanted);
            var (at, height) = (graph[point], graph.Height(point));
            double? toRight = null, toLeft = null;
            foreach (var other in index.CrossSection(at, new Point(right.Z, -right.X), SharedUpTo))
            {
                var there = graph.Height(other.A) + (graph.Height(other.B) - graph.Height(other.A)) * other.Fraction;
                if (Math.Abs(there - height) > SharedHeight) continue;
                var half = Math.Abs(other.Offset) / 2;
                if (other.Offset > 1) toRight = Math.Min(toRight ?? half, half);
                else if (other.Offset < -1) toLeft = Math.Min(toLeft ?? half, half);
            }
            return new TunnelEnd(at, height, right, toRight, toLeft);
        }

        for (var a = 0; a < graph.Count; a++)
        {
            foreach (var b in graph.Neighbours(a))
            {
                if (a > b || !graph.Way(a, b).Tunnel) continue;
                var right = RightOf(a, b);
                pieces.Add(new(End(a, right), End(b, right)));
                foreach (var (mouth, inner) in new[] { (a, b), (b, a) })
                    if (graph.Neighbours(mouth).Any(n => !graph.Way(mouth, n).Tunnel))
                        portals.Add(new(End(mouth, right), Unit(graph[inner] - graph[mouth])));
            }
        }
        return new TunnelLayout(pieces, portals);
    }
}
