namespace Weltgleis.Core.Network;

/// <summary>A point in the scene. Y is up.</summary>
public readonly record struct Position(double X, double Y, double Z);

/// <summary>A straight piece: a mast, a beam or a stretch of wire.</summary>
/// <param name="Across">The diameter of a wire in metres, 0 for everything else.</param>
public readonly record struct Strut(Position From, Position To, double Across = 0);

/// <summary>A mast as a place to stand.</summary>
/// <param name="Towards">Unit direction to the tracks that it serves.</param>
public readonly record struct CatenaryMast(Point At, double Rail, Point Towards);

/// <summary>What holds the wires over one track at a support.</summary>
/// <param name="Forward">Unit direction of the track.</param>
/// <param name="Stagger">Metres that the contact wire is to the right of the middle of the track.</param>
/// <param name="Root">Metres to the right of the track where the cantilever begins.</param>
/// <param name="Hanging">Whether it begins at a post below a portal and not at a mast.</param>
public readonly record struct CatenaryArm(Point At, double Rail, Point Forward, double Stagger, double Root, bool Hanging);

/// <summary>The beam of a portal from end to end.</summary>
public readonly record struct CatenaryPortal(Point From, Point To, double Rail);

public sealed class CatenaryLayout
{
    public List<Strut> Masts { get; } = [];
    public List<Strut> Beams { get; } = [];
    public List<Strut> Wires { get; } = [];

    // The same again as whole things, for detailed models. All of them are exactly where the struts are.
    public List<CatenaryMast> Stands { get; } = [];
    public List<CatenaryArm> Arms { get; } = [];
    public List<CatenaryPortal> Portals { get; } = [];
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
    public const double PortalHeight = 7.6;    // m, the middle of the beam over several tracks
    /// <summary>Metres from the track to the post that hangs from a portal, half way to the next track.</summary>
    public const double HangerOffset = 1.9;
    /// <summary>Diameters in metres: contact wire Ri 100, carrying wire Bz II 50 and droppers. Estimates, see docs/models.md.</summary>
    public const double ContactAcross = 0.012, CarrierAcross = 0.009, DropperAcross = 0.005;

    private const double Sag = 1.1, Stagger = 0.2, PortalReach = 30, PortalGap = 9;

    public static CatenaryLayout Build(TrackGraph graph) => new Builder(graph).Build();

    private sealed class Builder
    {
        private readonly TrackGraph _graph;
        private readonly CatenaryLayout _layout = new();
        private readonly List<List<int>> _chains;
        private readonly List<double[]> _distances = [];
        private readonly List<SortedSet<double>> _supports = [];
        // For each support that has something to hold on to: where the arm begins, in metres to the right of its track.
        private readonly Dictionary<(int Chain, double Distance), (double Root, bool Hanging)> _roots = [];
        private readonly Dictionary<(int, int), (int Chain, int Index)> _where = [];
        private readonly TrackIndex _index;

        public Builder(TrackGraph graph)
        {
            _graph = graph;
            _chains = graph.Chains().ToList();
            _index = new TrackIndex(graph);
            for (var c = 0; c < _chains.Count; c++)
            {
                var chain = _chains[c];
                var distance = new double[chain.Count];
                for (var i = 1; i < chain.Count; i++)
                {
                    var (a, b) = (chain[i - 1], chain[i]);
                    distance[i] = distance[i - 1] + (graph[b] - graph[a]).Length;
                    _where[(a, b)] = (c, i - 1);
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
            for (var c = 0; c < _chains.Count; c++)
            {
                Arms(c);
                Wires(c);
            }
            return _layout;
        }

        /// <summary>Position, unit direction and link of a chain at a distance along it.</summary>
        private (Point At, double Height, Point Forward, WayData Way) Locate(int c, double distance)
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
                direction * (1 / Math.Max(direction.Length, 1e-9)), _graph.Way(a, b));
        }

        private void Support(int c, double distance)
        {
            _supports[c].Add(distance);
            var (at, rail, forward, way) = Locate(c, distance);
            // In a tunnel the wire hangs from the roof; there are no masts to draw.
            if (!way.Electrified || way.Tunnel) return;
            var right = new Point(-forward.Z, forward.X);

            // Tracks on another level, for example on a bridge above, do not share a portal.
            var cluster = Cluster(_index.CrossSection(at, forward, PortalReach).Where(h =>
                _graph.Way(h.A, h.B).Electrified
                && Math.Abs(_graph.Height(h.A) + (_graph.Height(h.B) - _graph.Height(h.A)) * h.Fraction - rail) <= 2).ToList());
            var others = new List<(int Chain, double Distance, double Offset, double Sense)> { (c, distance, 0, 1) };
            foreach (var hit in cluster)
            {
                var (chain, i) = _where.TryGetValue((hit.A, hit.B), out var w) ? w : _where[(hit.B, hit.A)];
                if (chain == c) continue;
                var along = _distances[chain];
                var fraction = _chains[chain][i] == hit.A ? hit.Fraction : 1 - hit.Fraction;
                var there = along[i] + (along[i + 1] - along[i]) * fraction;
                _supports[chain].Add(there);
                var their = _graph[_chains[chain][i + 1]] - _graph[_chains[chain][i]];
                others.Add((chain, there, hit.Offset, their.X * forward.X + their.Z * forward.Z < 0 ? -1 : 1));
            }

            Position At(double offset, double height) =>
                new(at.X + right.X * offset, rail + height, at.Z + right.Z * offset);
            void Mast(double offset, int side)
            {
                _layout.Masts.Add(new(At(offset, -0.6), At(offset, 8)));
                _layout.Stands.Add(new(at + right * offset, rail, right * -side));
            }
            bool Free(double offset) => IsFree(at + right * offset, rail);

            var (left, far) = (cluster.Count > 0 ? cluster.Min(h => h.Offset) : 0,
                cluster.Count > 0 ? cluster.Max(h => h.Offset) : 0);
            if (far - left < 1)
            {
                // One track: a mast on whichever side is free, with a cantilever.
                var side = Free(MastOffset) ? MastOffset : Free(-MastOffset) ? -MastOffset : 0;
                if (side == 0) return;
                Mast(side, Math.Sign(side));
                _roots[(c, distance)] = (side, false);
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
                Mast(offset, sign);
            }
            if (ends.Count == 0) return;
            var (from, to) = (Math.Min(ends[0], left), Math.Max(ends[^1], far));
            _layout.Beams.Add(new(At(from, PortalHeight), At(to, PortalHeight)));
            _layout.Portals.Add(new(at + right * from, at + right * to, rail));
            // Each track has a post of its own on the side where there is more beam.
            foreach (var (chain, there, offset, sense) in others)
                _roots[(chain, there)] = (sense * (to - offset >= offset - from ? HangerOffset : -HangerOffset), true);
        }

        /// <summary>The group of neighbouring tracks around offset zero.</summary>
        private static List<CrossingTrack> Cluster(List<CrossingTrack> hits)
        {
            if (hits.Count == 0) return hits;
            var own = Enumerable.Range(0, hits.Count).MinBy(i => Math.Abs(hits[i].Offset));
            var (from, to) = (own, own);
            while (from > 0 && hits[from].Offset - hits[from - 1].Offset <= PortalGap) from--;
            while (to < hits.Count - 1 && hits[to + 1].Offset - hits[to].Offset <= PortalGap) to++;
            return hits.GetRange(from, to - from + 1);
        }

        private bool IsFree(Point at, double rail) => _index.Near(at, MastClearance + 6).All(link =>
        {
            var (a, b) = (_graph[link.A], _graph[link.B]);
            var d = b - a;
            var t = Math.Clamp(((at - a).X * d.X + (at - a).Z * d.Z) / Math.Max(d.X * d.X + d.Z * d.Z, 1e-9), 0, 1);
            return Math.Abs(_graph.Height(link.A) - rail) > 4 || (a + d * t - at).Length >= MastClearance;
        });

        private void Arms(int c)
        {
            var index = 0;
            foreach (var distance in _supports[c])
            {
                var stagger = Stagger * (index++ % 2 == 0 ? 1 : -1);
                if (!_roots.TryGetValue((c, distance), out var root)) continue;
                var (at, rail, forward, _) = Locate(c, distance);
                _layout.Arms.Add(new(at, rail, forward, stagger, root.Root, root.Hanging));
            }
        }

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
                    var (at, rail, forward, way) = Locate(c, from + (to - from) * t);
                    // The contact wire zigzags so that it wears the pantograph evenly.
                    var side = Stagger * (span % 2 == 0 ? 1 : -1) * (1 - 2 * t);
                    var contact = new Position(at.X - forward.Z * side, rail + ContactHeight, at.Z + forward.X * side);
                    var carrier = new Position(at.X, rail + ContactHeight + SystemHeight - 4 * Sag * t * (1 - t), at.Z);
                    return (contact, carrier, way.Electrified);
                }

                var last = Sample(0);
                for (var k = 1; k <= steps; k++)
                {
                    var next = Sample(k);
                    if (last.Electrified && next.Electrified)
                    {
                        _layout.Wires.Add(new(last.Contact, next.Contact, ContactAcross));
                        _layout.Wires.Add(new(last.Carrier, next.Carrier, CarrierAcross));
                        if (k < steps) _layout.Wires.Add(new(next.Contact, next.Carrier, DropperAcross));
                    }
                    last = next;
                }
            }
        }
    }
}
