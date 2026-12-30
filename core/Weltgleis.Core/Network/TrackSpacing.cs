namespace Weltgleis.Core.Network;

/// <summary>Tells how far the next track is on both sides, for example to fill the ballast between two of them. Safe to use from several threads.</summary>
public sealed class TrackSpacing(TrackGraph graph)
{
    private const double SameLevel = 0.6; // m of height, more is a step or a bridge
    private const double Itself = 0.1;    // m, closer than this it is the track itself

    private readonly TrackIndex _index = new(graph);

    /// <summary>For each point of a chain the metres to the next track on the left and on the right, infinite if there is none.</summary>
    /// <param name="reach">Metres within which other tracks count.</param>
    public (double Left, double Right)[] Along(IReadOnlyList<int> chain, double reach)
    {
        var result = new (double Left, double Right)[chain.Count];
        for (var i = 0; i < chain.Count; i++)
        {
            var (before, after) = (chain[Math.Max(i - 1, 0)], chain[Math.Min(i + 1, chain.Count - 1)]);
            var direction = graph[after] - graph[before];
            var tunnel = chain.Count > 1 && graph.Way(chain[Math.Max(i - 1, 0)], chain[Math.Max(i, 1)]).Tunnel;
            var (left, right) = (double.PositiveInfinity, double.PositiveInfinity);
            foreach (var other in _index.CrossSection(graph[chain[i]], direction * (1 / Math.Max(direction.Length, 1e-9)), reach))
            {
                if (Math.Abs(other.Offset) < Itself || graph.Way(other.A, other.B).Tunnel != tunnel) continue;
                var height = graph.Height(other.A) + (graph.Height(other.B) - graph.Height(other.A)) * other.Fraction;
                if (Math.Abs(height - graph.Height(chain[i])) > SameLevel) continue;
                if (other.Offset > 0) right = Math.Min(right, other.Offset);
                else left = Math.Min(left, -other.Offset);
            }
            result[i] = (left, right);
        }
        return result;
    }
}
