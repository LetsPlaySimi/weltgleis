namespace Weltgleis.Core.Network;

/// <summary>
/// Derives the height of the rails from the height of the ground, which is noisy, has holes where roads pass
/// under the line and says nothing about bridges. A Whittaker smoother: stay close to the ground, bend as
/// little as possible, and give less weight to points that are far off. See docs/physics.md.
/// </summary>
internal static class HeightProfile
{
    /// <param name="Length">m, shorter ups and downs are removed.</param>
    /// <param name="OutlierScale">m, further off than this counts less and less.</param>
    /// <param name="Above">How much ground above the rails counts compared to ground below them.</param>
    private sealed record Smoothing(double Length, double OutlierScale, double Above);

    // Both chosen on two lines. The coarse one was fitted to the result of the fine one: a surface model with 30 m
    // between its heights shows trees, roofs and the slopes beside the line, which are nearly always too high.
    private static readonly Smoothing Fine = new(300, 0.3, 1), Coarse = new(2000, 1, 0.1);

    private const int StructureMargin = 6;      // points (30 m) around bridges that are not trusted either
    private const int Reweightings = 8;

    private readonly record struct Term(int A, int B, int C, double CoefficientA, double CoefficientC, double Weight);

    /// <summary>Height per point above the origin, or an empty array if the data has no heights.</summary>
    public static double[] Solve(List<Point> points, List<(int A, int B, int C)> passages, List<List<int>> neighbours,
        List<(double Sum, int Count)> ground, List<bool> structure, double originHeight, bool coarse)
    {
        var n = points.Count;
        var smoothing = coarse ? Coarse : Fine;
        if (ground.All(g => g.Count == 0)) return [];

        var distrusted = structure.ToArray();
        for (var step = 0; step < StructureMargin; step++)
        {
            var next = (bool[])distrusted.Clone();
            for (var i = 0; i < n; i++)
                if (distrusted[i])
                    foreach (var neighbour in neighbours[i]) next[neighbour] = true;
            distrusted = next;
        }

        var mean = ground.Where(g => g.Count > 0).Average(g => g.Sum / g.Count) - originHeight;
        var target = ground.Select(g => g.Count > 0 ? g.Sum / g.Count - originHeight : mean).ToArray();
        var trust = Enumerable.Range(0, n).Select(i => ground[i].Count > 0 && !distrusted[i] ? 1.0 : 0.0).ToArray();

        // The bending of a passage with unequal spacing, scaled so that it is a - 2b + c for equal spacing.
        const double s = TrackGraph.Spacing;
        var lambda = Math.Pow(smoothing.Length / (2 * Math.PI * s), 4);
        var terms = passages.Select(p =>
        {
            var before = Math.Max((points[p.B] - points[p.A]).Length, 0.5);
            var after = Math.Max((points[p.C] - points[p.B]).Length, 0.5);
            var k = 2 * s / (before + after);
            return new Term(p.A, p.B, p.C, k * s / before, k * s / after, lambda * (before + after) / (2 * s));
        }).ToArray();

        var matrix = new SparseCholesky(n, terms.SelectMany(t => new[] { (t.A, t.B), (t.B, t.C), (t.A, t.C) }));
        var height = (double[])target.Clone();
        var weight = (double[])trust.Clone();
        for (var round = 0; round < Reweightings; round++)
        {
            matrix.Clear();
            var right = new double[n];
            for (var i = 0; i < n; i++)
            {
                // A tiny pull towards the data keeps the system solvable where nothing else does.
                matrix.Add(i, i, weight[i] + 1e-6);
                right[i] = (weight[i] + 1e-6) * target[i];
            }
            foreach (var t in terms)
            {
                var (a, c) = (t.CoefficientA, t.CoefficientC);
                var b = -(a + c);
                matrix.Add(t.A, t.A, t.Weight * a * a);
                matrix.Add(t.B, t.B, t.Weight * b * b);
                matrix.Add(t.C, t.C, t.Weight * c * c);
                matrix.Add(t.A, t.B, t.Weight * a * b);
                matrix.Add(t.B, t.C, t.Weight * b * c);
                matrix.Add(t.A, t.C, t.Weight * a * c);
            }
            height = matrix.Solve(right);
            for (var i = 0; i < n; i++)
            {
                var off = target[i] - height[i];
                weight[i] = trust[i] * Math.Min(1, smoothing.OutlierScale / Math.Max(Math.Abs(off), 1e-9))
                    * (off > 0 ? smoothing.Above : 1);
            }
        }
        return height;
    }
}
