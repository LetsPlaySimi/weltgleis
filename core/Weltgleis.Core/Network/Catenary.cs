namespace Weltgleis.Core.Network;

/// <summary>A point in the scene. Y is up.</summary>
public readonly record struct Position(double X, double Y, double Z);

/// <summary>A straight piece: a mast, a beam or a stretch of wire.</summary>
public readonly record struct Strut(Position From, Position To);

public sealed class CatenaryLayout
{
    public List<Strut> Masts { get; } = [];
    public List<Strut> Beams { get; } = [];
    public List<Strut> Wires { get; } = [];
}

/// <summary>
/// Places masts, portals and wires over all electrified track of a network. A single track gets a mast with a
/// cantilever on a free side, tracks next to each other share a portal. The dimensions are approximate values
/// for German catenary, for looks only.
/// </summary>
public static class Catenary
{
    public const double ContactHeight = 5.5;   // m above the top of rail
    public const double SystemHeight = 1.6;    // m, carrying wire above the contact wire at the supports
    public const double Spacing = 65;          // m between supports
    public const double MastOffset = 3.2;      // m from the track centre
    public const double MastClearance = 2.5;   // m, no mast closer than this to any track

    private const double Sag = 1.1, Stagger = 0.2, PortalReach = 30, PortalGap = 9, Cell = 20;

    private readonly record struct Hit(double Offset, int A, int B, double Fraction);

    public static CatenaryLayout Build(TrackGraph graph) => new Builder(graph).Build();

    private sealed class Builder
    {
        private readonly TrackGraph _graph;
        private readonly CatenaryLayout _layout = new();
        private readonly List<List<int>> _chains;
        private readonly List<double[]> _distances = [];
        private readonly List<SortedSet<double>> _supports = [];
        private readonly Dictionary<(int, int), (int Chain, int Index)> _where = [];
        private readonly Dictionary<(int, int), List<(int A, int B)>> _cells = [];

        public Builder(TrackGraph graph)
        {
            _graph = graph;
            _chains = graph.Chains().ToList();
            for (var c = 0; c < _chains.Count; c++)
            {
                var chain = _chains[c];
                var distance = new double[chain.Count];
                for (var i = 1; i < chain.Count; i++)
                {
                    var (a, b) = (chain[i - 1], chain[i]);
                    distance[i] = distance[i - 1] + (graph[b] - graph[a]).Length;
                    _where[(a, b)] = (c, i - 1);
                    foreach (var cell in new[] { CellOf(graph[a]), CellOf(graph[b]) }.Distinct())
                    {
                        if (!_cells.TryGetValue(cell, out var links)) _cells[cell] = links = [];
                        links.Add((a, b));
                    }
                }
                _distances.Add(distance);
                _supports.Add([]);
            }
        }

        public CatenaryLayout Build()
        {
            // Long tracks first: they set the rhythm, the others fill the gaps.
            foreach (var c in Enumerable.Range(0, _chains.Count).OrderByDescending(c => _distances[c][^1]))
            {
                var length = _distances[c][^1];
                foreach (var end in new[] { 0.0, length })
                    if (!_supports[c].Any(s => Math.Abs(s - end) < 20)) Support(c, end);

                for (var s = _supports[c].Min; s < _supports[c].Max;)
                {
                    var next = _supports[c].First(x => x > s);
                    if (next - s > Spacing + 10) Support(c, s + Math.Min(Spacing, (next - s) / 2));
                    else s = next;
                }
            }
            for (var c = 0; c < _chains.Count; c++) Wires(c);
            return _layout;
        }

        /// <summary>Position, unit direction and link of a chain at a distance along it.</summary>
        private (Point At, double Height, Point Forward, bool Electrified) Locate(int c, double distance)
        {
            var (chain, along) = (_chains[c], _distances[c]);
            var i = Array.BinarySearch(along, distance);
            if (i < 0) i = ~i - 1;
            i = Math.Clamp(i, 0, chain.Count - 2);
            var (a, b) = (chain[i], chain[i + 1]);
            var step = along[i + 1] - along[i];
            var t = step == 0 ? 0 : Math.Clamp((distance - along[i]) / step, 0, 1);
            var direction = _graph[b] - _graph[a];
            return (_graph[a] + direction * t, _graph.Height(a) + (_graph.Height(b) - _graph.Height(a)) * t,
                direction * (1 / Math.Max(direction.Length, 1e-9)), _graph.Way(a, b).Electrified);
        }

        private void Support(int c, double distance)
        {
            _supports[c].Add(distance);
            var (at, rail, forward, electrified) = Locate(c, distance);
            if (!electrified) return;
            var right = new Point(-forward.Z, forward.X);

            var cluster = Cluster(CrossSection(at, rail, forward, right));
            foreach (var hit in cluster)
            {
                var (chain, i) = _where.TryGetValue((hit.A, hit.B), out var w) ? w : _where[(hit.B, hit.A)];
                if (chain == c) continue;
                var along = _distances[chain];
                var fraction = _chains[chain][i] == hit.A ? hit.Fraction : 1 - hit.Fraction;
                _supports[chain].Add(along[i] + (along[i + 1] - along[i]) * fraction);
            }

            Position At(double offset, double height) =>
                new(at.X + right.X * offset, rail + height, at.Z + right.Z * offset);
            void Mast(double offset) => _layout.Masts.Add(new(At(offset, -0.6), At(offset, 8)));
            bool Free(double offset) => IsFree(at + right * offset, rail);

            var (left, far) = (cluster.Count > 0 ? cluster.Min(h => h.Offset) : 0,
                cluster.Count > 0 ? cluster.Max(h => h.Offset) : 0);
            if (far - left < 1)
            {
                // One track: a mast on whichever side is free, with a cantilever.
                var side = Free(MastOffset) ? MastOffset : Free(-MastOffset) ? -MastOffset : 0;
                if (side == 0) return;
                Mast(side);
                _layout.Beams.Add(new(At(side, ContactHeight + SystemHeight), At(0, ContactHeight + SystemHeight)));
                _layout.Beams.Add(new(At(side, ContactHeight + 0.3), At(0, ContactHeight)));
                return;
            }

            // Several tracks: a portal across all of them.
            var ends = new List<double>();
            foreach (var (edge, sign) in new[] { (left, -1), (far, 1) })
            {
                var offset = new[] { 0.0, 1.5, 3 }.Select(extra => edge + sign * (MastOffset + extra)).FirstOrDefault(Free, double.NaN);
                if (double.IsNaN(offset)) continue;
                ends.Add(offset);
                Mast(offset);
            }
            if (ends.Count == 0) return;
            _layout.Beams.Add(new(At(Math.Min(ends[0], left), 7.6), At(Math.Max(ends[^1], far), 7.6)));
        }

        /// <summary>All electrified tracks crossing the line at right angles to the track through a point.</summary>
        private List<Hit> CrossSection(Point at, double rail, Point forward, Point right)
        {
            var hits = new List<Hit>();
            foreach (var (a, b) in Near(at, PortalReach))
            {
                var (pa, pb) = (_graph[a] - at, _graph[b] - at);
                var (ta, tb) = (pa.X * forward.X + pa.Z * forward.Z, pb.X * forward.X + pb.Z * forward.Z);
                if (ta * tb > 0 || ta == tb) continue;
                var f = ta / (ta - tb);
                var q = pa + (pb - pa) * f;
                var offset = q.X * right.X + q.Z * right.Z;
                var height = _graph.Height(a) + (_graph.Height(b) - _graph.Height(a)) * f;
                // Tracks on another level, for example on a bridge above, do not share a portal.
                if (Math.Abs(offset) > PortalReach || Math.Abs(height - rail) > 2 || !_graph.Way(a, b).Electrified) continue;
                hits.Add(new(offset, a, b, f));
            }
            return hits.OrderBy(h => h.Offset).ToList();
        }

        /// <summary>The group of neighbouring tracks around offset zero.</summary>
        private static List<Hit> Cluster(List<Hit> hits)
        {
            if (hits.Count == 0) return hits;
            var own = Enumerable.Range(0, hits.Count).MinBy(i => Math.Abs(hits[i].Offset));
            var (from, to) = (own, own);
            while (from > 0 && hits[from].Offset - hits[from - 1].Offset <= PortalGap) from--;
            while (to < hits.Count - 1 && hits[to + 1].Offset - hits[to].Offset <= PortalGap) to++;
            return hits.GetRange(from, to - from + 1);
        }

        private bool IsFree(Point at, double rail) => Near(at, MastClearance + 6).All(link =>
        {
            var (a, b) = (_graph[link.A], _graph[link.B]);
            var d = b - a;
            var t = Math.Clamp(((at - a).X * d.X + (at - a).Z * d.Z) / Math.Max(d.X * d.X + d.Z * d.Z, 1e-9), 0, 1);
            return Math.Abs(_graph.Height(link.A) - rail) > 4 || (a + d * t - at).Length >= MastClearance;
        });

        private IEnumerable<(int A, int B)> Near(Point at, double radius)
        {
            var (low, high) = (CellOf(at - new Point(radius, radius)), CellOf(at + new Point(radius, radius)));
            var found = new HashSet<(int, int)>();
            for (var x = low.Item1; x <= high.Item1; x++)
                for (var z = low.Item2; z <= high.Item2; z++)
                    if (_cells.TryGetValue((x, z), out var links))
                        found.UnionWith(links);
            return found;
        }

        private static (int, int) CellOf(Point p) => ((int)Math.Floor(p.X / Cell), (int)Math.Floor(p.Z / Cell));

        private void Wires(int c)
        {
            var supports = _supports[c].ToList();
            for (var span = 0; span + 1 < supports.Count; span++)
            {
                var (from, to) = (supports[span], supports[span + 1]);
                var steps = Math.Max(1, (int)Math.Ceiling((to - from) / 10));
                (Position Contact, Position Carrier, bool Electrified) Sample(int k)
                {
                    var t = (double)k / steps;
                    var (at, rail, forward, electrified) = Locate(c, from + (to - from) * t);
                    // The contact wire zigzags so that it wears the pantograph evenly.
                    var side = Stagger * (span % 2 == 0 ? 1 : -1) * (1 - 2 * t);
                    var contact = new Position(at.X - forward.Z * side, rail + ContactHeight, at.Z + forward.X * side);
                    var carrier = new Position(at.X, rail + ContactHeight + SystemHeight - 4 * Sag * t * (1 - t), at.Z);
                    return (contact, carrier, electrified);
                }

                var last = Sample(0);
                for (var k = 1; k <= steps; k++)
                {
                    var next = Sample(k);
                    if (last.Electrified && next.Electrified)
                    {
                        _layout.Wires.Add(new(last.Contact, next.Contact));
                        _layout.Wires.Add(new(last.Carrier, next.Carrier));
                        if (k < steps) _layout.Wires.Add(new(next.Contact, next.Carrier));
                    }
                    last = next;
                }
            }
        }
    }
}
