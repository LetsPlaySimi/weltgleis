namespace Weltgleis.Core.Network;

/// <summary>Finds lines that run beside a track, for platforms, roofs and fences.</summary>
public static class TrackFollower
{
    private const double Longest = 2000; // m
    private const double Every = 10;     // m between the points of the line

    /// <summary>
    /// A line from one place to another that keeps beside the track near the first one. The distance to the track
    /// changes evenly from that of the start to that of the end.
    /// </summary>
    /// <param name="fixedDistance">Metres from the middle of the track instead, on the side of the start.</param>
    /// <returns>Null if there is no track near both places that runs from one to the other.</returns>
    public static List<Point>? Beside(TrackGraph graph, Point from, Point to, double? fixedDistance = null)
    {
        if (graph.Nearest(from) is not { } first) return null;
        foreach (var second in graph.Neighbours(first))
        {
            var chain = new List<int> { first, second };
            var length = (graph[second] - graph[first]).Length;
            while (length < Longest)
            {
                var distance = (graph[chain[^1]] - to).Length;
                // Past the end: the last point was nearer to it and close enough to be beside the track.
                if ((graph[chain[^2]] - to).Length <= distance && Across(chain.Count - 2, to) is var (along, side)
                    && Math.Abs(along) < 2 * TrackGraph.Spacing && Math.Abs(side) < 20) return Line(chain);
                if (graph.Continuations(chain[^2], chain[^1]).Cast<int?>().FirstOrDefault() is not { } next) break;
                length += (graph[next] - graph[chain[^1]]).Length;
                chain.Add(next);
            }

            (double Along, double Side) Across(int i, Point place)
            {
                var forward = Forward(chain, i);
                var d = place - graph[chain[i]];
                return (d.X * forward.X + d.Z * forward.Z, -d.X * forward.Z + d.Z * forward.X);
            }
        }
        return null;

        Point Forward(List<int> chain, int i)
        {
            var d = graph[chain[Math.Min(i + 1, chain.Count - 1)]] - graph[chain[Math.Max(i - 1, 0)]];
            return d * (1 / Math.Max(d.Length, 1e-9));
        }

        List<Point> Line(List<int> chain)
        {
            double Side(int i, Point place)
            {
                var (f, d) = (Forward(chain, i), place - graph[chain[i]]);
                return -d.X * f.Z + d.Z * f.X;
            }
            var last = chain.Count - 2;
            var (start, end) = (Side(0, from), Side(last, to));
            if (fixedDistance is { } metres) start = end = start < 0 ? -metres : metres;
            var line = new List<Point>();
            var step = Math.Max(1, (int)Math.Round(Every / TrackGraph.Spacing));
            for (var i = 0; ; i = Math.Min(i + step, last))
            {
                var forward = Forward(chain, i);
                line.Add(graph[chain[i]] + new Point(-forward.Z, forward.X) * (start + (end - start) * i / Math.Max(1, last)));
                if (i == last) return line;
            }
        }
    }
}
