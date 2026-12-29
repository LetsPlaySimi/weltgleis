namespace Weltgleis.Core.Network;

/// <summary>
/// Derives the height of the rails from the height of the ground, which is noisy, has holes where roads pass
/// under the line and says nothing about bridges. A Whittaker smoother: stay close to the ground, bend as
/// little as possible, and give less weight to points that are far off. See docs/physics.md.
/// </summary>
internal static class HeightProfile
{
    private const double SmoothingLength = 300; // m, shorter ups and downs are removed (chosen on two lines)
    private const double OutlierScale = 0.3;    // m, further off than this counts less and less
    private const int StructureMargin = 6;      // points (30 m) around bridges that are not trusted either
    private const int Reweightings = 8;

    private readonly record struct Term(int A, int B, int C, double CoefficientA, double CoefficientC, double Weight);

    /// <summary>Height per point above the origin, or an empty array if the data has no heights.</summary>
    public static double[] Solve(List<Point> points, List<(int A, int B, int C)> passages, List<List<int>> neighbours,
        List<(double Sum, int Count)> ground, List<bool> structure, double originHeight)
    {
        var n = points.Count;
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
        var lambda = Math.Pow(SmoothingLength / (2 * Math.PI * s), 4);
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
                weight[i] = trust[i] * Math.Min(1, OutlierScale / Math.Max(Math.Abs(target[i] - height[i]), 1e-9));
        }
        return height;
    }
}
