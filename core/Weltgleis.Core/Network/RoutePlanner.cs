namespace Weltgleis.Core.Network;

/// <summary>Finds ways through the network without ever reversing. A route is a list of graph points.</summary>
public sealed class RoutePlanner(TrackGraph graph)
{
    private const double ServicePenalty = 4, WrongDirectionPenalty = 1.5; // cost factors (estimates)

    /// <summary>
    /// The cheapest way that starts by running from <paramref name="from"/> to <paramref name="next"/> and
    /// reaches a target point. Returns null if there is none.
    /// </summary>
    public List<int>? Find(int from, int next, Func<int, double?> targetCost) => Find([(from, next, 0)], targetCost);

    /// <summary>The same with a choice of beginnings, each with a cost of its own.</summary>
    public List<int>? Find(IEnumerable<(int From, int Next, double Cost)> starts, Func<int, double?> targetCost) =>
        Find(starts, [targetCost]);

    /// <summary>The same over several targets that have to be reached one after the other.</summary>
    public List<int>? Find(IEnumerable<(int From, int Next, double Cost)> starts, IReadOnlyList<Func<int, double?>> targets)
    {
        var best = new Dictionary<(int, int, int), double>();
        var previous = new Dictionary<(int, int, int), (int, int, int)>();
        var queue = new PriorityQueue<(int From, int At, int Stage), double>();
        foreach (var (from, next, cost) in starts)
        {
            best[(from, next, 0)] = cost;
            queue.Enqueue((from, next, 0), cost);
        }

        ((int, int, int) State, double Cost)? found = null;

        while (queue.TryDequeue(out var state, out var cost))
        {
            if (cost > best[state]) continue;
            if (found is { } f && cost >= f.Cost) break;
            if (targets[state.Stage](state.At) is { } extra)
            {
                if (state.Stage < targets.Count - 1) Reach((state.From, state.At, state.Stage + 1), cost + extra);
                else if (found is null || cost + extra < found.Value.Cost) found = (state, cost + extra);
            }
            foreach (var to in graph.Continuations(state.From, state.At))
                Reach((state.At, to, state.Stage), cost + Cost(state.At, to));

            void Reach((int, int, int) following, double candidate)
            {
                if (best.TryGetValue(following, out var known) && known <= candidate) return;
                best[following] = candidate;
                previous[following] = state;
                queue.Enqueue(following, candidate);
            }
        }

        if (found is not { } goal) return null;
        var path = new List<int> { goal.State.Item2 };
        var current = goal.State;
        while (previous.TryGetValue(current, out var before))
        {
            path.Add(current.Item1);
            current = before;
        }
        path.Add(current.Item2);
        path.Add(current.Item1);
        path.Reverse();
        // The loop adds the second point twice when the goal is not the start itself.
        return path.Where((p, i) => i == 0 || p != path[i - 1]).ToList();
    }

    public double Cost(int a, int b)
    {
        var way = graph.Way(a, b);
        var cost = (graph[b] - graph[a]).Length;
        if (way.Service) cost *= ServicePenalty;
        if (way.Direction != 0 && (way.Direction > 0) != graph.IsForward(a, b)) cost *= WrongDirectionPenalty;
        return cost;
    }

    /// <summary>Goes straight on from the end of a route for the given distance, as far as there is track.</summary>
    public void Extend(List<int> route, double distance)
    {
        var seen = new HashSet<int>(route);
        while (distance > 0 && route.Count > 1)
        {
            var next = graph.Continuations(route[^2], route[^1]).Cast<int?>().FirstOrDefault();
            if (next is not { } point || !seen.Add(point)) return;
            distance -= (graph[point] - graph[route[^1]]).Length;
            route.Add(point);
        }
    }
}
