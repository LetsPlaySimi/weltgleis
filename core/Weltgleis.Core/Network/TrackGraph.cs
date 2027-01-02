namespace Weltgleis.Core.Network;

public readonly record struct Point(double X, double Z)
{
    public static Point operator +(Point a, Point b) => new(a.X + b.X, a.Z + b.Z);
    public static Point operator -(Point a, Point b) => new(a.X - b.X, a.Z - b.Z);
    public static Point operator *(Point a, double f) => new(a.X * f, a.Z * f);
    public double Length => Math.Sqrt(X * X + Z * Z);

    /// <summary>Angle between two directions in degrees.</summary>
    public static double Angle(Point a, Point b)
    {
        var cos = (a.X * b.X + a.Z * b.Z) / Math.Max(a.Length * b.Length, 1e-12);
        return Math.Acos(Math.Clamp(cos, -1, 1)) * 180 / Math.PI;
    }
}

/// <summary>
/// The network as evenly spaced points along the <see cref="TrackCurves"/>. A light smoothing takes the last corners
/// out, so that curve radius and heading are believable.
/// </summary>
public sealed class TrackGraph
{
    public const double Spacing = 5;            // m
    private const double SmoothingLength = 40;  // m, shorter wiggles are removed (estimate)
    internal const double MaxTurn = 40;         // degrees, more would be reversing

    private readonly List<Point> _points = [];
    private readonly List<List<int>> _neighbours = [];
    private readonly List<bool> _isSwitch = [];
    private readonly Dictionary<(int, int), WayData> _ways = [];

    public TrackGraph(NetworkData data)
    {
        (Data, Side) = (data, new RunningSide(this));
        Build(data);
        Smooth();
        _heights = HeightProfile.Solve(_points, Passages(), _neighbours, _ground, _structure, data.OriginHeight,
            data.HeightSpacing is not null);
    }

    public NetworkData Data { get; private set; }

    /// <summary>
    /// The same track with other data beside it, such as signals and walls. Nodes and ways have to be the same, because
    /// the track itself is not computed again.
    /// </summary>
    public TrackGraph With(NetworkData data)
    {
        if (data.Nodes.Length != Data.Nodes.Length || data.Ways.Length != Data.Ways.Length)
            throw new ArgumentException("That is another network.");
        var other = (TrackGraph)MemberwiseClone();
        other.Data = data;
        return other;
    }
    internal RunningSide Side { get; }
    /// <summary>Whether the map shows that trains keep to the left here.</summary>
    public bool RunsOnLeft() => Side.RunsOnLeft();
    public int Count => _points.Count;
    public Point this[int point] => _points[point];
    public IReadOnlyList<int> Neighbours(int point) => _neighbours[point];
    /// <summary>Whether tracks part at a point, and do not merely cross.</summary>
    public bool IsSwitch(int point) => _isSwitch[point];
    /// <summary>Height of the top of rail above the scene zero, in metres.</summary>
    public double Height(int point) => _heights.Length == 0 ? 0 : _heights[point];
    /// <summary>The properties of the track between two neighbouring points.</summary>
    public WayData Way(int a, int b) => _ways[a < b ? (a, b) : (b, a)];
    /// <summary>Whether running from a to b follows the node order of the way.</summary>
    public bool IsForward(int a, int b) => _forward.Contains((a, b));

    /// <summary>The point next to a place, if there is one within 15 m.</summary>
    public int? Nearest(Point place)
    {
        const double cell = 15;
        static (int X, int Z) CellOf(Point p) => ((int)Math.Floor(p.X / cell), (int)Math.Floor(p.Z / cell));
        _cells ??= Enumerable.Range(0, Count).ToLookup(i => CellOf(_points[i]));
        var (x, z) = CellOf(place);
        return Enumerable.Range(x - 1, 3).SelectMany(cx => Enumerable.Range(z - 1, 3).SelectMany(cz => _cells[(cx, cz)]))
            .Select(i => (Point: i, Distance: (_points[i] - place).Length)).Where(p => p.Distance <= cell)
            .OrderBy(p => p.Distance).Select(p => (int?)p.Point).FirstOrDefault();
    }

    private ILookup<(int, int), int>? _cells;
    private readonly HashSet<(int, int)> _forward = [];
    private double[] _heights = [];
    private readonly List<(double Sum, int Count)> _ground = [];
    private readonly List<bool> _structure = [];

    private readonly record struct Edge(long From, long To, WayData Way, bool Forward, double FromShare, double ToShare);

    /// <summary>Where a train coming from <paramref name="from"/> can go on from <paramref name="at"/>.</summary>
    public IEnumerable<int> Continuations(int from, int at)
    {
        var heading = _points[at] - _points[from];
        var possible = _neighbours[at]
            .Where(n => n != from)
            .Select(n => (Point: n, Turn: Point.Angle(heading, _points[n] - _points[at])))
            .Where(c => c.Turn < MaxTurn)
            .OrderBy(c => c.Turn)
            .Select(c => c.Point);
        // Only a switch offers a choice; where tracks merely cross, a train goes straight on.
        return _isSwitch[at] || _neighbours[at].Count <= 2 ? possible : possible.Take(1);
    }

    /// <summary>Covers every link once, in long stretches that run straight through switches.</summary>
    public IEnumerable<List<int>> Chains()
    {
        var done = new HashSet<(int, int)>();
        bool Take(int a, int b) => done.Add(a < b ? (a, b) : (b, a));

        for (var start = 0; start < Count; start++)
        {
            foreach (var second in _neighbours[start])
            {
                if (!Take(start, second)) continue;
                var chain = new List<int> { start, second };
                void Grow()
                {
                    while (Continuations(chain[^2], chain[^1]).Cast<int?>().FirstOrDefault() is { } next
                           && Take(chain[^1], next))
                        chain.Add(next);
                }
                Grow();
                chain.Reverse(); // and backwards from the start
                Grow();
                yield return chain;
            }
        }
    }

    private void Build(NetworkData data)
    {
        var nodes = data.Nodes.ToDictionary(n => n.Id);
        var curves = new TrackCurves(data);
        var adjacent = new Dictionary<long, List<Edge>>();
        foreach (var way in data.Ways)
        {
            // How far along the way each node is, as a share of its length; the ground heights refer to it.
            var share = new double[way.Nodes.Length];
            for (var i = 1; i < way.Nodes.Length; i++)
            {
                share[i] = share[i - 1] + (curves[way.Nodes[i]] - curves[way.Nodes[i - 1]]).Length;
            }
            for (var i = 1; i < share.Length && share[^1] > 0; i++) share[i] /= share[^1];

            for (var i = 1; i < way.Nodes.Length; i++)
            {
                var (a, b) = (way.Nodes[i - 1], way.Nodes[i]);
                if (a == b) continue;
                adjacent.TryAdd(a, []);
                adjacent.TryAdd(b, []);
                if (adjacent[a].Any(e => e.To == b)) continue;
                adjacent[a].Add(new(a, b, way, true, share[i - 1], share[i]));
                adjacent[b].Add(new(b, a, way, false, share[i], share[i - 1]));
            }
        }

        var index = new Dictionary<long, int>();
        int Junction(long id)
        {
            if (index.TryGetValue(id, out var i)) return i;
            return index[id] = Add(curves[id], nodes[id].Switch);
        }

        var visited = new HashSet<(long, long)>();
        // Chains run from one junction or end to the next. The second pass catches closed rings.
        foreach (var start in adjacent.Keys.OrderBy(id => adjacent[id].Count == 2).ThenBy(id => id))
        {
            foreach (var first in adjacent[start])
            {
                if (visited.Contains((start, first.To))) continue;
                var chain = new List<Edge>();
                var edge = first;
                while (true)
                {
                    visited.Add((edge.From, edge.To));
                    visited.Add((edge.To, edge.From));
                    chain.Add(edge);
                    if (adjacent[edge.To].Count != 2 || edge.To == start) break;
                    edge = adjacent[edge.To].First(e => e.To != edge.From);
                }
                Resample(chain, curves, Junction);
            }
        }
    }

    private void Resample(List<Edge> chain, TrackCurves curves, Func<long, int> junction)
    {
        var lengths = chain.Select(e => (curves[e.To] - curves[e.From]).Length).ToArray();
        var total = lengths.Sum();
        var count = Math.Max(1, (int)Math.Round(total / Spacing));
        var previous = junction(chain[0].From);
        Note(previous, chain[0].Way, chain[0].FromShare);
        var (segment, before) = (0, 0.0);
        for (var i = 1; i <= count; i++)
        {
            var target = total * i / count;
            var middle = total * (i - 0.5) / count;
            while (segment < chain.Count - 1 && before + lengths[segment] < middle) before += lengths[segment++];
            var (way, forward) = (chain[segment].Way, chain[segment].Forward);
            while (segment < chain.Count - 1 && before + lengths[segment] < target) before += lengths[segment++];
            var edge = chain[segment];
            var t = lengths[segment] == 0 ? 0 : Math.Clamp((target - before) / lengths[segment], 0, 1);
            var point = curves.At(edge.From, edge.To, t);
            var current = i == count ? junction(chain[^1].To) : Add(point, false);
            Note(current, edge.Way, edge.FromShare + (edge.ToShare - edge.FromShare) * t);
            Connect(previous, current, way, forward);
            previous = current;
        }
    }

    /// <summary>Remembers what the data says about the height at a point.</summary>
    private void Note(int point, WayData way, double share)
    {
        if (way.Bridge || way.Tunnel)
        {
            _structure[point] = true;
            return;
        }
        if (way.Ground is not { Length: > 1 } ground) return;
        var at = Math.Clamp(share, 0, 1) * (ground.Length - 1);
        var i = Math.Min((int)at, ground.Length - 2);
        if (ground[i] is not { } a || ground[i + 1] is not { } b) return;
        var (sum, count) = _ground[point];
        _ground[point] = (sum + a + (b - a) * (at - i), count + 1);
    }

    private int Add(Point point, bool isSwitch)
    {
        _points.Add(point);
        _neighbours.Add([]);
        _isSwitch.Add(isSwitch);
        _ground.Add((0, 0));
        _structure.Add(false);
        return _points.Count - 1;
    }

    private void Connect(int a, int b, WayData way, bool forward)
    {
        if (a == b || _neighbours[a].Contains(b)) return;
        _neighbours[a].Add(b);
        _neighbours[b].Add(a);
        _ways[a < b ? (a, b) : (b, a)] = way;
        _forward.Add(forward ? (a, b) : (b, a));
    }

    /// <summary>Every way a train can run through a point: from a, through b, to c.</summary>
    private List<(int A, int B, int C)> Passages()
    {
        var passages = new List<(int A, int B, int C)>();
        for (var b = 0; b < Count; b++)
            foreach (var a in _neighbours[b])
                foreach (var c in _neighbours[b])
                    if (a < c && Point.Angle(_points[b] - _points[a], _points[c] - _points[b]) < MaxTurn)
                        passages.Add((a, b, c));
        return passages;
    }

    /// <summary>
    /// Minimises the distance to the original points plus the bending (second difference) along every passage,
    /// by Gauss-Seidel iteration.
    /// </summary>
    private void Smooth()
    {
        var weight = Math.Pow(SmoothingLength / (2 * Math.PI * Spacing), 4);
        var original = _points.ToArray();
        var of = new List<(int A, int B, int C)>[Count];
        for (var i = 0; i < Count; i++) of[i] = [];
        foreach (var passage in Passages())
        {
            of[passage.A].Add(passage);
            of[passage.B].Add(passage);
            of[passage.C].Add(passage);
        }

        for (var iteration = 0; iteration < 100; iteration++)
        {
            for (var i = 0; i < Count; i++)
            {
                // Dead ends stay where they are.
                if (_neighbours[i].Count < 2) continue;
                var sum = original[i];
                var divisor = 1.0;
                foreach (var (a, b, c) in of[i])
                {
                    var factor = i == b ? -2 : 1;
                    var rest = _points[a] - _points[b] * 2 + _points[c] - _points[i] * factor;
                    sum -= rest * (weight * factor);
                    divisor += weight * factor * factor;
                }
                _points[i] = sum * (1 / divisor);
            }
        }
    }
}
