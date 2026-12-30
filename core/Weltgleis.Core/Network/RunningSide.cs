using System.Collections.Concurrent;

namespace Weltgleis.Core.Network;

/// <summary>
/// On which of two parallel tracks a train belongs. The map often does not say; then the rule of the country counts,
/// which is part of the route file.
/// </summary>
internal sealed class RunningSide(TrackGraph graph)
{
    // m between the middles of two tracks of one line. In stations there may be a platform between them.
    private const double Closest = 3, Furthest = 15;
    private const double Parallel = 15; // degrees
    private const double Evidence = 500; // m of track that have to agree before a line counts as running on the left

    private readonly Lazy<TrackIndex> _index = new(() => new TrackIndex(graph));
    private readonly ConcurrentDictionary<(int, int), (bool Left, bool Right)> _beside = new();

    /// <summary>Whether a train from a to b would be on the side for the other direction.</summary>
    public bool IsWrong(int a, int b)
    {
        var way = graph.Way(a, b);
        if (way.Direction != 0) return (way.Direction > 0) != graph.IsForward(a, b);
        if (way.Service) return false;
        // Between two others, or alone, every track is as good as any other.
        var (left, right) = Beside(a, b);
        return left != right && (graph.Data.KeepLeft ? left : right);
    }

    /// <summary>Whether trains keep to the left, judged by the tracks whose direction the map gives.</summary>
    public bool RunsOnLeft()
    {
        var (onLeft, onRight) = (0.0, 0.0);
        for (var a = 0; a < graph.Count; a++)
            foreach (var b in graph.Neighbours(a))
            {
                var way = graph.Way(a, b);
                if (way.Service || way.Direction == 0 || (way.Direction > 0) != graph.IsForward(a, b)) continue;
                var (left, right) = Beside(a, b);
                if (left == right) continue;
                if (right) onLeft += (graph[b] - graph[a]).Length;
                else onRight += (graph[b] - graph[a]).Length;
            }
        return onLeft > onRight && onLeft > Evidence;
    }

    /// <summary>Whether running lines lie to the left and to the right, seen from a to b.</summary>
    private (bool Left, bool Right) Beside(int a, int b) => a < b ? Find(a, b)
        : Find(b, a) is var (left, right) ? (right, left) : default;

    private (bool Left, bool Right) Find(int a, int b) => _beside.GetOrAdd((a, b), _ =>
    {
        var forward = graph[b] - graph[a];
        forward *= 1 / Math.Max(forward.Length, 1e-9);
        var others = _index.Value.CrossSection((graph[a] + graph[b]) * 0.5, forward, Furthest).Where(t =>
        {
            if (Math.Abs(t.Offset) < Closest || graph.Way(t.A, t.B).Service) return false;
            var angle = Point.Angle(forward, graph[t.B] - graph[t.A]);
            return Math.Min(angle, 180 - angle) < Parallel;
        }).ToList();
        return (others.Any(t => t.Offset < 0), others.Any(t => t.Offset > 0));
    });
}
