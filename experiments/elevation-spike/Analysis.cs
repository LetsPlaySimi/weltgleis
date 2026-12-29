/// <summary>Compares height profiles from GLO-30 with a reference built from the 1 m terrain model.</summary>
static class Analysis
{
    const double SpacingMetres = 10;
    const int GradientWindow = 10; // samples, so 100 m

    public static void Run(string dir, string title)
    {
        var samples = File.ReadAllLines(Path.Combine(dir, "samples.csv")).Select(l => l.Split(',')).ToList();
        var structure = samples.Select(s => s[3] == "1" || s[4] == "1").ToArray();
        var dgm = Read(Path.Combine(dir, "dgm1.txt"));
        var glo = Read(Path.Combine(dir, "glo30.txt"));

        // Under bridges and inside tunnels the terrain is not the track, so those samples get no weight.
        // Structures are widened by 30 m: portals and bridge ends are rarely mapped to the metre.
        var open = Enumerable.Range(0, structure.Length)
            .Select(i => !Enumerable.Range(i - 3, 7).Any(j => j >= 0 && j < structure.Length && structure[j])).ToArray();
        var weights = open.Select(o => o ? 1.0 : 0.0).ToArray();
        // Unmapped underpasses leave holes in the terrain model, so the reference is outlier-resistant too.
        var reference = SmoothRobust(dgm, weights, 300, scaleAbove: 0.3, scaleBelow: 0.3);

        Console.WriteLine($"## {title}");
        Console.WriteLine("| Profile | height RMS m | height max m | gradient RMS permille | steepest permille |");
        Console.WriteLine("|---|---|---|---|---|");
        Row("reference (DGM1)", reference, reference, open);
        Row("DGM1 raw", dgm, reference, open);
        Row("GLO-30 raw", glo, reference, open);
        var columns = new Dictionary<string, double[]> { ["reference"] = reference, ["glo30_raw"] = glo };
        foreach (var length in new double[] { 300, 600, 1200, 2400 })
        {
            var plain = Smooth(glo, weights, length);
            var robust = SmoothRobust(glo, weights, length, scaleAbove: 1, scaleBelow: 2);
            Row($"GLO-30 smoothed {length} m", plain, reference, open);
            Row($"GLO-30 smoothed {length} m, outlier-resistant", robust, reference, open);
            columns[$"glo30_{length}"] = robust;
        }

        File.WriteAllLines(Path.Combine(dir, "profiles.csv"),
            new[] { "distance," + string.Join(',', columns.Keys) }.Concat(Enumerable.Range(0, dgm.Length)
                .Select(i => $"{i * SpacingMetres}," + string.Join(',', columns.Values.Select(v => v[i].ToString("F2"))))));
    }

    static void Row(string name, double[] profile, double[] reference, bool[] open)
    {
        // Errors only count where the terrain model can know the truth. The steepest gradient counts everywhere.
        var errors = Enumerable.Range(0, profile.Length).Where(i => open[i]).Select(i => Math.Abs(profile[i] - reference[i])).ToArray();
        var gradient = Gradients(profile);
        var truth = Gradients(reference);
        var gradientErrors = Enumerable.Range(0, gradient.Length)
            .Where(i => open[i] && open[i + GradientWindow]).Select(i => gradient[i] - truth[i]).ToArray();
        Console.WriteLine($"| {name} | {Rms(errors):F2} | {errors.Max():F2} | {Rms(gradientErrors):F1} | {gradient.Max(Math.Abs):F1} |");
    }

    static double Rms(double[] values) => Math.Sqrt(values.Average(v => v * v));

    static double[] Gradients(double[] z) => Enumerable.Range(0, z.Length - GradientWindow)
        .Select(i => 1000 * (z[i + GradientWindow] - z[i]) / (GradientWindow * SpacingMetres)).ToArray();

    static double[] Read(string path) => File.ReadAllLines(path).Select(double.Parse).ToArray();

    /// <summary>Downweights samples that lie further from the curve than the given scales.</summary>
    static double[] SmoothRobust(double[] heights, double[] weights, double length, double scaleAbove, double scaleBelow)
    {
        var current = (double[])weights.Clone();
        var result = Smooth(heights, current, length);
        for (var iteration = 0; iteration < 10; iteration++)
        {
            for (var i = 0; i < heights.Length; i++)
            {
                var residual = heights[i] - result[i];
                var scale = residual > 0 ? scaleAbove : scaleBelow;
                current[i] = weights[i] * Math.Min(1, scale / Math.Max(Math.Abs(residual), 1e-9));
            }
            result = Smooth(heights, current, length);
        }
        return result;
    }

    /// <summary>
    /// Whittaker smoother: minimises sum w(z-h)^2 + lambda * sum (second difference of z)^2.
    /// Variations shorter than roughly <paramref name="length"/> metres are suppressed.
    /// </summary>
    static double[] Smooth(double[] h, double[] w, double length)
    {
        var n = h.Length;
        var lambda = Math.Pow(length / (2 * Math.PI * SpacingMetres), 4);
        var a = new double[n, 3]; // a[i, k] = matrix element (i, i - k), symmetric with bandwidth 2
        for (var i = 0; i < n; i++) a[i, 0] = w[i] + 1e-9;
        double[] d = [1, -2, 1];
        for (var row = 0; row + 2 < n; row++)
            for (var j = 0; j < 3; j++)
                for (var k = 0; k <= j; k++)
                    a[row + j, j - k] += lambda * d[j] * d[k];

        var l = new double[n, 3];
        for (var i = 0; i < n; i++)
            for (var j = Math.Max(0, i - 2); j <= i; j++)
            {
                var sum = a[i, i - j];
                for (var k = Math.Max(0, i - 2); k < j; k++) sum -= l[i, i - k] * l[j, j - k];
                l[i, i - j] = i == j ? Math.Sqrt(sum) : sum / l[j, 0];
            }

        var z = new double[n];
        for (var i = 0; i < n; i++)
        {
            var sum = w[i] * h[i];
            for (var k = Math.Max(0, i - 2); k < i; k++) sum -= l[i, i - k] * z[k];
            z[i] = sum / l[i, 0];
        }
        for (var i = n - 1; i >= 0; i--)
        {
            var sum = z[i];
            for (var k = i + 1; k <= Math.Min(n - 1, i + 2); k++) sum -= l[k, k - i] * z[k];
            z[i] = sum / l[i, 0];
        }
        return z;
    }
}
