namespace Weltgleis.Core.Looks;

/// <summary>
/// Random numbers that belong to a thing or a place in the real world, so that it looks the same after every start, on
/// every route and from both directions. Things on the map have a number that never changes. For everything else the
/// numbers come from smooth random fields on the globe: routes store places rounded to a centimetre, and a grid of cells
/// would tip over at the edges of its cells, while a smooth field hardly moves.
/// </summary>
public readonly struct Variation
{
    /// <summary>
    /// Metres over which a field changes. Much more than the error of a place, and less than the distance between two
    /// trees or masts, so that neighbours have nothing to do with each other.
    /// </summary>
    public const double Grain = 2.5;
    private const double EarthRadius = 6_371_000;

    private readonly double _latitude, _longitude;
    private readonly ulong _id;
    private readonly bool _hasId;

    private Variation(double latitude, double longitude, ulong id, bool hasId) =>
        (_latitude, _longitude, _id, _hasId) = (latitude, longitude, id, hasId);

    /// <summary>For something without a number of its own. Degrees.</summary>
    public static Variation At(double latitude, double longitude) => new(latitude, longitude, 0, false);

    /// <summary>For something with a number that never changes, such as that of a node in OpenStreetMap.</summary>
    public static Variation Of(long id) => new(0, 0, Mix((ulong)id), true);

    /// <summary>For something that is known by its name.</summary>
    public static Variation Of(string name)
    {
        var hash = 14695981039346656037UL;
        foreach (var letter in name) hash = (hash ^ letter) * 1099511628211UL;
        return new(0, 0, Mix(hash), true);
    }

    /// <summary>A number from 0 to 1, all equally likely. Different purposes have nothing to do with each other.</summary>
    public double Value(int purpose) => _hasId ? ToUnit(Mix(_id + (ulong)purpose * 0x9E3779B97F4A7C15UL)) : Field(_latitude, _longitude, Grain, purpose);

    /// <summary>One of several things, each as likely as its weight says.</summary>
    public int Pick(int purpose, params ReadOnlySpan<double> weights)
    {
        // The highest of u^(1/weight) wins with a chance in proportion to the weight. Unlike a threshold on a single number
        // this does not depend on the order, and it only changes where two are equally strong.
        var (best, highest) = (0, double.NegativeInfinity);
        for (var i = 0; i < weights.Length; i++)
        {
            if (weights[i] <= 0) continue;
            var strength = Math.Log(Math.Max(Value(purpose * 64 + i + 1_000_000), 1e-12)) / weights[i];
            if (strength > highest) (best, highest) = (i, strength);
        }
        return best;
    }

    /// <summary>One of a number of things that are equally likely.</summary>
    public int Pick(int purpose, int count)
    {
        Span<double> weights = stackalloc double[count];
        weights.Fill(1);
        return Pick(purpose, weights);
    }

    /// <summary>A smooth random field on the globe. At any place all values from 0 to 1 are equally likely.</summary>
    /// <param name="size">Metres over which it changes.</param>
    public static double Field(double latitude, double longitude, double size, int purpose)
    {
        // In space instead of in degrees, so that there is no seam and no pole.
        var (sinLatitude, cosLatitude) = Math.SinCos(latitude * Math.PI / 180);
        var (sinLongitude, cosLongitude) = Math.SinCos(longitude * Math.PI / 180);
        var scale = EarthRadius / size;
        var (x, y, z) = (cosLatitude * cosLongitude * scale, cosLatitude * sinLongitude * scale, sinLatitude * scale);
        var (i, j, k) = ((long)Math.Floor(x), (long)Math.Floor(y), (long)Math.Floor(z));
        var (u, v, w) = (Smooth(x - i), Smooth(y - j), Smooth(z - k));
        // Normally distributed numbers at the corners, weighted so that the sum is normally distributed everywhere.
        var (sum, squares) = (0.0, 0.0);
        for (var corner = 0; corner < 8; corner++)
        {
            var (di, dj, dk) = (corner & 1, corner >> 1 & 1, corner >> 2);
            var weight = (di == 1 ? u : 1 - u) * (dj == 1 ? v : 1 - v) * (dk == 1 ? w : 1 - w);
            if (weight == 0) continue;
            sum += weight * Normal(i + di, j + dj, k + dk, purpose);
            squares += weight * weight;
        }
        return Cumulative(sum / Math.Sqrt(squares));
    }

    /// <summary>
    /// Chooses a kind for each of many things so that two that stand close together are seldom the same. The answer does not
    /// depend on the order.
    /// </summary>
    /// <param name="near">The indices of the others close to one of them.</param>
    public static int[] PickApart(IReadOnlyList<Variation> things, int purpose, int count, Func<int, IEnumerable<int>> near)
    {
        var first = new int[things.Count];
        var rank = new double[things.Count];
        for (var i = 0; i < things.Count; i++) (first[i], rank[i]) = (things[i].Pick(purpose, count), things[i].Value(purpose + 500_000));
        if (count < 2) return first;
        var result = new int[things.Count];
        Span<double> weights = stackalloc double[count];
        for (var i = 0; i < things.Count; i++)
        {
            weights.Fill(1);
            // The one with the higher rank keeps its first choice, the other takes something that nobody around has chosen.
            var gives = false;
            var taken = 0;
            foreach (var other in near(i))
            {
                if (other == i) continue;
                gives |= first[other] == first[i] && rank[other] > rank[i];
                if (weights[first[other]] > 0 && ++taken < count) weights[first[other]] = 0;
            }
            if (gives && taken < count) weights[first[i]] = 0;
            result[i] = gives ? things[i].Pick(purpose, weights) : first[i];
        }
        return result;
    }

    private static double Smooth(double t) => t * t * (3 - 2 * t);

    private static double Normal(long i, long j, long k, int purpose)
    {
        var hash = Mix(Mix(Mix((ulong)i * 0x9E3779B97F4A7C15UL ^ (ulong)purpose) + (ulong)j * 0xC2B2AE3D27D4EB4FUL) + (ulong)k * 0x165667B19E3779F9UL);
        var (a, b) = (ToUnit(hash), ToUnit(Mix(hash)));
        return Math.Sqrt(-2 * Math.Log(1 - a)) * Math.Cos(2 * Math.PI * b);
    }

    /// <summary>The share of a normal distribution below a value (Abramowitz and Stegun 26.2.17).</summary>
    private static double Cumulative(double x)
    {
        var t = 1 / (1 + 0.2316419 * Math.Abs(x));
        var tail = Math.Exp(-x * x / 2) / Math.Sqrt(2 * Math.PI)
            * t * (0.319381530 + t * (-0.356563782 + t * (1.781477937 + t * (-1.821255978 + t * 1.330274429))));
        return Math.Clamp(x > 0 ? 1 - tail : tail, 0, 1);
    }

    // SplitMix64.
    private static ulong Mix(ulong z)
    {
        unchecked
        {
            z += 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }
    }

    private static double ToUnit(ulong hash) => (hash >> 11) * (1.0 / (1UL << 53));
}
