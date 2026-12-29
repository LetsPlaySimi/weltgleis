namespace Weltgleis.Core.Network;

/// <summary>
/// Solves symmetric positive definite systems whose matrix has the sparsity of a track network. The unknowns
/// are renumbered along the tracks (reverse Cuthill-McKee), so that every row only reaches back a little and
/// a Cholesky factorisation that stores just that stretch is fast.
/// </summary>
internal sealed class SparseCholesky
{
    private readonly int[] _order;    // new index to old
    private readonly int[] _position; // old index to new
    private readonly int[] _first;    // first stored column of each row
    private readonly double[][] _rows;

    /// <summary><paramref name="couplings"/> lists the pairs of unknowns that share a matrix element.</summary>
    public SparseCholesky(int size, IEnumerable<(int A, int B)> couplings)
    {
        var adjacent = new HashSet<int>[size];
        for (var i = 0; i < size; i++) adjacent[i] = [];
        foreach (var (a, b) in couplings)
        {
            if (a == b) continue;
            adjacent[a].Add(b);
            adjacent[b].Add(a);
        }

        _order = Order(adjacent);
        _position = new int[size];
        for (var i = 0; i < size; i++) _position[_order[i]] = i;
        _first = new int[size];
        _rows = new double[size][];
        for (var i = 0; i < size; i++)
        {
            _first[i] = adjacent[_order[i]].Select(n => _position[n]).Append(i).Min();
            _rows[i] = new double[i - _first[i] + 1];
        }
    }

    public void Clear()
    {
        foreach (var row in _rows) Array.Clear(row);
    }

    /// <summary>Adds to the element (a, b) and, by symmetry, to (b, a). Call once per pair.</summary>
    public void Add(int a, int b, double value)
    {
        var (i, j) = (_position[a], _position[b]);
        if (i < j) (i, j) = (j, i);
        _rows[i][j - _first[i]] += value;
    }

    /// <summary>Factorises the matrix in place and solves for one right hand side.</summary>
    public double[] Solve(double[] right)
    {
        var n = _rows.Length;
        for (var i = 0; i < n; i++)
        {
            var (row, first) = (_rows[i], _first[i]);
            for (var j = first; j <= i; j++)
            {
                var (other, otherFirst) = (_rows[j], _first[j]);
                var sum = row[j - first];
                for (var k = Math.Max(first, otherFirst); k < j; k++) sum -= row[k - first] * other[k - otherFirst];
                row[j - first] = i == j
                    ? Math.Sqrt(sum > 0 ? sum : throw new InvalidOperationException("Matrix is not positive definite."))
                    : sum / other[j - otherFirst];
            }
        }

        var x = new double[n];
        for (var i = 0; i < n; i++)
        {
            var sum = right[_order[i]];
            for (var k = _first[i]; k < i; k++) sum -= _rows[i][k - _first[i]] * x[k];
            x[i] = sum / _rows[i][i - _first[i]];
        }
        for (var i = n - 1; i >= 0; i--)
        {
            x[i] /= _rows[i][i - _first[i]];
            for (var k = _first[i]; k < i; k++) x[k] -= _rows[i][k - _first[i]] * x[i];
        }

        var result = new double[n];
        for (var i = 0; i < n; i++) result[_order[i]] = x[i];
        return result;
    }

    private static int[] Order(HashSet<int>[] adjacent)
    {
        var order = new List<int>(adjacent.Length);
        var seen = new bool[adjacent.Length];
        // Start each connected part at a point with few neighbours, such as the end of a track.
        foreach (var candidate in Enumerable.Range(0, adjacent.Length).OrderBy(i => adjacent[i].Count))
        {
            if (seen[candidate]) continue;
            // The point furthest from there lies at an end of the part, which gives narrow levels.
            var start = Breadth(candidate, new bool[adjacent.Length])[^1];
            order.AddRange(Breadth(start, seen));
        }
        order.Reverse();
        return order.ToArray();

        List<int> Breadth(int from, bool[] visited)
        {
            var found = new List<int> { from };
            visited[from] = true;
            for (var head = 0; head < found.Count; head++)
                foreach (var next in adjacent[found[head]].OrderBy(i => adjacent[i].Count))
                {
                    if (visited[next]) continue;
                    visited[next] = true;
                    found.Add(next);
                }
            return found;
        }
    }
}
