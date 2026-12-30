namespace Weltgleis.Core.Network;

/// <summary>
/// The course of the track between the points of the map. A map draws a curve as straight pieces from point to
/// point; here every piece becomes an arc, so that one runs into the next without a corner. The points are only as
/// exact as somebody drew them, so they may move a little if that makes the line smoother.
/// </summary>
/// <remarks>
/// Least squares: wherever a train can pass from one piece to the next, the turn at the point has to be made by the
/// arcs on both sides, each taking the half of its own bend. That alone does not say which side bends how much. Long
/// pieces that bulge far from their straight line are therefore unlikely, which keeps straights beside curves
/// straight. All limits are estimates, chosen on the test lines.
/// </remarks>
public sealed class TrackCurves
{
    private const double PointError = 0.3;      // m, how far the points of the map are off
    private const double Corner = 0.002;        // rad, turns this small may stay at a point
    private const double Bulge = 1;             // m between the arc and the straight line
    private const double Bend = 1 / 200.0;      // 1/m, few tracks are tighter
    private const double Change = 1 / 500.0;    // 1/m from one piece to the next
    private const double Tightest = 1 / 100.0;  // 1/m, never more than this
    private const double Shortest = 0.5;        // m

    private readonly Dictionary<long, Point> _points;
    private readonly Dictionary<(long, long), double> _bends = [];

    public TrackCurves(NetworkData data)
    {
        _points = data.Nodes.ToDictionary(n => n.Id, n => new Point(n.X, n.Z));
        Fit(data);
    }

    /// <summary>Where a point of the map ends up.</summary>
    public Point this[long node] => _points[node];

    /// <summary>A place between two neighbouring points of a way.</summary>
    /// <param name="share">0 at the first point, 1 at the second.</param>
    public Point At(long from, long to, double share)
    {
        var (a, b) = (_points[from], _points[to]);
        var bend = from < to ? _bends.GetValueOrDefault((from, to)) : -_bends.GetValueOrDefault((to, from));
        var step = b - a;
        // A parabola with the bend of the arc. (-Z, X) is square to the way, on the side to which a positive bend turns.
        return a + step * share + new Point(-step.Z, step.X) * (-bend * step.Length / 2 * share * (1 - share));
    }

    private void Fit(NetworkData data)
    {
        var neighbours = new Dictionary<long, List<long>>();
        var pieces = new Dictionary<(long, long), int>();
        foreach (var way in data.Ways)
            foreach (var (a, b) in way.Nodes.Zip(way.Nodes.Skip(1)))
            {
                if (a == b || !pieces.TryAdd(a < b ? (a, b) : (b, a), pieces.Count)) continue;
                foreach (var (from, to) in new[] { (a, b), (b, a) })
                {
                    if (!neighbours.TryGetValue(from, out var list)) neighbours[from] = list = [];
                    list.Add(to);
                }
            }
        if (pieces.Count == 0) return;

        // Unknowns: the bend of each piece in units of Bend, then how far each point moves in x and z.
        var moves = neighbours.Keys.Order().Select((id, i) => (id, Index: pieces.Count + 2 * i)).ToDictionary(p => p.id, p => p.Index);
        var size = pieces.Count + 2 * moves.Count;
        var equations = new List<(int[] Unknowns, double[] Factors, double Result)>();
        foreach (var ((a, b), piece) in pieces)
        {
            var length = (_points[b] - _points[a]).Length;
            equations.Add(([piece], [1], 0));
            equations.Add(([piece], [Bend * length * length / 8 / Bulge], 0));
        }
        foreach (var move in moves.Values)
        {
            equations.Add(([move], [1 / PointError], 0));
            equations.Add(([move + 1], [1 / PointError], 0));
        }
        foreach (var (at, around) in neighbours)
            for (var i = 0; i < around.Count; i++)
                for (var j = i + 1; j < around.Count; j++)
                {
                    var (before, after) = (_points[at] - _points[around[i]], _points[around[j]] - _points[at]);
                    if (Point.Angle(before, after) >= TrackGraph.MaxTurn) continue;
                    var (first, firstSign) = Piece(around[i], at);
                    var (second, secondSign) = Piece(at, around[j]);
                    var (firstLength, secondLength) = (Math.Max(before.Length, Shortest), Math.Max(after.Length, Shortest));
                    var turn = Math.Atan2(before.X * after.Z - before.Z * after.X, before.X * after.X + before.Z * after.Z);
                    // What a move of the points does to the heading of either piece.
                    var u = new Point(-before.Z, before.X) * (1 / (firstLength * firstLength));
                    var v = new Point(-after.Z, after.X) * (1 / (secondLength * secondLength));
                    var (p, q, r) = (moves[around[i]], moves[at], moves[around[j]]);
                    equations.Add((
                        [first, second, p, p + 1, q, q + 1, r, r + 1],
                        new[]
                        {
                            firstSign * firstLength * Bend / 2, secondSign * secondLength * Bend / 2,
                            -u.X, -u.Z, u.X + v.X, u.Z + v.Z, -v.X, -v.Z,
                        }.Select(f => f / Corner).ToArray(),
                        turn / Corner));
                    equations.Add(([first, second], [firstSign * Bend / Change, -secondSign * Bend / Change], 0));
                }

        var matrix = new SparseCholesky(size, equations.SelectMany(e => Pairs(e.Unknowns)));
        var right = new double[size];
        foreach (var (unknowns, factors, result) in equations)
            for (var i = 0; i < unknowns.Length; i++)
            {
                right[unknowns[i]] += factors[i] * result;
                for (var j = i; j < unknowns.Length; j++) matrix.Add(unknowns[i], unknowns[j], factors[i] * factors[j]);
            }
        var solution = matrix.Solve(right);

        foreach (var (key, piece) in pieces) _bends[key] = Math.Clamp(solution[piece] * Bend, -Tightest, Tightest);
        foreach (var (id, move) in moves) _points[id] += new Point(solution[move], solution[move + 1]);

        // A bend counts from the smaller to the larger id; the other way round it turns to the other side.
        (int Index, int Sign) Piece(long from, long to) => from < to ? (pieces[(from, to)], 1) : (pieces[(to, from)], -1);
    }

    private static IEnumerable<(int, int)> Pairs(int[] unknowns)
    {
        for (var i = 0; i < unknowns.Length; i++)
            for (var j = i + 1; j < unknowns.Length; j++) yield return (unknowns[i], unknowns[j]);
    }
}
