using Weltgleis.Core.Network;

namespace Weltgleis.Core.Terrain;

/// <summary>
/// Finds retaining walls along the track in a detailed terrain model. Earth banks are built no steeper than
/// about 1:1.5; where the ground next to the line drops or rises faster than 1:1, a wall holds it.
/// </summary>
public static class WallDetector
{
    private const int Nearest = 3, Furthest = 25;    // m from the track centre
    private const double NarrowestShoulder = 3.6;    // m, a wall is drawn no closer, to clear the ballast
    private const double Step = 2;                   // m of height within 2 m across, which counts as a wall
    private const double LevelBelow = 1.5;           // m the ground at the track may lie below the rails
    private const double LevelAbove = 0.8;
    private const int Gap = 2, ShortestRun = 4;      // points, 5 m apart
    private const double NarrowestGap = 4;           // m between a wall and another track for a gap with its own wall
    private const int ReachToOpening = 4;            // points a wall is carried on to a street under the line
    private const double OpeningDepth = 2.5;         // m of ground below the rails that make an opening

    private readonly record struct Find(bool Cut, double Offset, double Low, double High);

    /// <param name="graph">Track with heights.</param>
    /// <param name="ground">Height of the ground above sea level at a place in scene coordinates.</param>
    public static WallData[] Detect(TrackGraph graph, Func<double, double, double?> ground)
    {
        var index = new TrackIndex(graph);
        var walls = new List<WallData>();
        foreach (var chain in graph.Chains())
        {
            foreach (var side in new[] { 1, -1 })
            {
                var finds = new Find?[chain.Count];
                var right = new Point[chain.Count];
                for (var i = 0; i < chain.Count; i++)
                {
                    var along = graph[chain[Math.Min(i + 1, chain.Count - 1)]] - graph[chain[Math.Max(i - 1, 0)]];
                    var forward = along * (1 / Math.Max(along.Length, 1e-9));
                    right[i] = new Point(-forward.Z, forward.X);
                    // Inside a tunnel the hill is above the track, not beside it.
                    var inTunnel = graph.Neighbours(chain[i]).Any(n => graph.Way(chain[i], n).Tunnel);
                    finds[i] = inTunnel ? null : At(graph, index, ground, chain[i], forward, side);
                }
                var under = chain.Select(point =>
                    ground(graph[point].X, graph[point].Z) - graph.Data.OriginHeight - graph.Height(point) ?? 0).ToArray();
                walls.AddRange(Join(graph, chain, right, finds, under, side));
            }
        }
        return walls.ToArray();
    }

    private static Find? At(TrackGraph graph, TrackIndex index, Func<double, double, double?> ground,
        int point, Point forward, int side)
    {
        var (at, rail) = (graph[point], graph.Height(point));
        var outward = new Point(-forward.Z, forward.X) * side;
        double? Relative(double offset)
        {
            var p = at + outward * offset;
            return ground(p.X, p.Z) - graph.Data.OriginHeight - rail;
        }
        bool Level(double? h) => h is { } v && v >= -LevelBelow && v <= LevelAbove;

        for (var o = 0; o < Nearest - 1; o++)
            if (!Level(Relative(o))) return null;

        for (var offset = Nearest; offset <= Furthest; offset++)
        {
            var (before, after) = (Relative(offset - 1), Relative(offset + 1));
            if (before is not { } near || after is not { } far) return null;
            if (!Level(near)) return null; // a gentle slope starts before any wall
            if (Math.Abs(far - near) < Step) continue;

            var cut = far > near;
            // Another track right behind the step: on the same level there is nothing to hold up (further out,
            // with a gap between, each side needs its own wall), and a wall seen from below is already drawn by
            // the higher track.
            foreach (var other in index.CrossSection(at, forward, offset + 6))
            {
                if (other.Offset * side < 1) continue;
                var height = graph.Height(other.A) + (graph.Height(other.B) - graph.Height(other.A)) * other.Fraction;
                if (cut || (Math.Abs(height - rail) < Step && other.Offset * side < offset + NarrowestGap)) return null;
            }

            var behind = new[] { 1, 2, 3 }.Select(k => Relative(offset + k)).OfType<double>().ToList();
            var formation = -TerrainShaper.FormationDepth;
            return cut
                ? new Find(true, offset, rail + formation, rail + Math.Max(far, behind.Max()))
                : new Find(false, offset, rail + Math.Min(far, behind.Min()), rail + formation);
        }
        return null;
    }

    /// <summary>Turns single finds into walls: bridges small gaps, drops short pieces and evens out jitter.</summary>
    private static IEnumerable<WallData> Join(TrackGraph graph, List<int> chain, Point[] right, Find?[] finds,
        double[] under, int side)
    {
        foreach (var cut in new[] { false, true })
        {
            var i = 0;
            while (i < finds.Length)
            {
                if (finds[i] is not { } first || first.Cut != cut) { i++; continue; }
                var run = new List<(int Index, Find Find)> { (i, first) };
                for (var j = i + 1; j < finds.Length && j - run[^1].Index <= Gap + 1; j++)
                    if (finds[j] is { } next && next.Cut == cut) run.Add((j, next));
                i = run[^1].Index + 1;
                if (run[^1].Index - run[0].Index + 1 < ShortestRun) continue;

                var points = run.Select((entry, k) =>
                {
                    var window = run.Skip(Math.Max(0, k - 2)).Take(5).Select(e => e.Find).ToList();
                    double Median(Func<Find, double> value) => window.Select(value).Order().ElementAt(window.Count / 2);
                    return (entry.Index, Find: new Find(cut, Median(f => f.Offset), Median(f => f.Low), Median(f => f.High)));
                }).ToList();

                double[] Place(double position, Find find)
                {
                    var (a, t) = ((int)Math.Floor(position), position - Math.Floor(position));
                    var b = Math.Min(a + 1, chain.Count - 1);
                    var p = graph[chain[a]] + (graph[chain[b]] - graph[chain[a]]) * t;
                    var q = p + right[a] * (side * Math.Max(find.Offset, NarrowestShoulder));
                    var origin = graph.Data.OriginHeight;
                    return [Round(q.X), Round(q.Z), Round(find.Low + origin), Round(find.High + origin)];
                }

                var line = points.Select(p => Place(p.Index, p.Find)).ToList();
                if (!cut)
                {
                    foreach (var step in new[] { -1, 1 })
                    {
                        var (end, find) = step < 0 ? points[0] : points[^1];
                        var added = ToOpening(under, end, step).Select(position =>
                            Place(position, find with { Low = Math.Min(find.Low, graph.Height(chain[(int)Math.Round(position + 0.4 * step)]) - OpeningDepth) })).ToList();
                        if (step > 0) line.AddRange(added);
                        else line.InsertRange(0, Enumerable.Reverse(added));
                    }
                }
                // The track is always on the left of a wall, seen along its points.
                if (side < 0) line.Reverse();
                yield return new WallData { Cut = cut, Points = line.ToArray() };
            }
        }
    }

    /// <summary>
    /// If an opening lies shortly beyond the end of a wall, the positions (in points along the chain) up to its
    /// edge, halfway between the last solid point and the first open one.
    /// </summary>
    private static IEnumerable<double> ToOpening(double[] under, int end, int step)
    {
        for (var k = 1; k <= ReachToOpening; k++)
        {
            var i = end + step * k;
            if (i < 0 || i >= under.Length) return [];
            if (under[i] < -OpeningDepth)
                return Enumerable.Range(1, k - 1).Select(j => (double)(end + step * j)).Append(i - 0.5 * step);
        }
        return [];
    }

    private static double Round(double value) => Math.Round(value, 2);
}
