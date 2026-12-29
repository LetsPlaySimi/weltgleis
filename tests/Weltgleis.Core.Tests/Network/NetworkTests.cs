using Weltgleis.Core.Network;

namespace Weltgleis.Core.Tests.Network;

public class NetworkTests
{
    private static NetworkData Network(NodeData[] nodes, params WayData[] ways) => new()
    {
        Format = 1,
        Name = "Test",
        Attribution = "none",
        OriginLatitude = 0,
        OriginLongitude = 0,
        From = "A",
        To = "B",
        Nodes = nodes,
        Ways = ways,
        Stations = [],
    };

    private static WayData Way(long id, params long[] nodes) => new() { Id = id, Nodes = nodes, Electrified = true };

    /// <summary>A stem from node 1 to the switch 2, going straight on to 3 and branching off to 4.</summary>
    private static NetworkData Fork() => Network(
        [new(1, 0, 0), new(2, 200, 0, Switch: true), new(3, 400, 0), new(4, 400, 30)],
        Way(10, 1, 2), Way(11, 2, 3), Way(12, 2, 4));

    private static int Nearest(TrackGraph graph, double x, double z) => Enumerable.Range(0, graph.Count)
        .MinBy(i => (graph[i] - new Point(x, z)).Length);

    [Fact]
    public void SmoothingTurnsACornerPolylineIntoABelievableCurve()
    {
        // A quarter circle of 300 m radius, drawn with a corner every 6 degrees (31 m) as a map might.
        var nodes = Enumerable.Range(0, 16)
            .Select(i => new NodeData(i + 1, 300 * Math.Sin(i * Math.PI / 30), 300 * (1 - Math.Cos(i * Math.PI / 30))))
            .ToArray();
        var graph = new TrackGraph(Network(nodes, Way(1, nodes.Select(n => n.Id).ToArray())));
        var start = Nearest(graph, 0, 0);
        var planner = new RoutePlanner(graph);
        var path = planner.Find(start, graph.Neighbours(start)[0], p => p == Nearest(graph, 300, 300) ? 0 : null)!;

        for (var i = 4; i < path.Count - 5; i++)
        {
            var turn = Point.Angle(graph[path[i]] - graph[path[i - 4]], graph[path[i + 4]] - graph[path[i]]);
            var radius = 4 * TrackGraph.Spacing / (turn * Math.PI / 180);
            Assert.InRange(radius, 220, 450);
        }
    }

    [Fact]
    public void RouteTakesEitherBranchButNeverReversesAtASwitch()
    {
        var graph = new TrackGraph(Fork());
        var start = Nearest(graph, 0, 0);
        var planner = new RoutePlanner(graph);
        var (straight, branch) = (Nearest(graph, 400, 0), Nearest(graph, 400, 30));

        Assert.NotNull(planner.Find(start, graph.Neighbours(start)[0], p => p == straight ? 0 : null));
        Assert.NotNull(planner.Find(start, graph.Neighbours(start)[0], p => p == branch ? 0 : null));
        // From one branch into the other would mean changing direction.
        Assert.Null(planner.Find(straight, graph.Neighbours(straight)[0], p => p == branch ? 0 : null));
    }

    [Fact]
    public void OverridesCorrectWaysAndNodes()
    {
        var overrides = NetworkOverrides.FromJson(
            """{ "ways": { "osm:way/10": { "speed": 25 } }, "nodes": { "osm:node/3": { "north": 2 } } }""");
        var data = Fork().Apply(overrides);
        Assert.Equal(25, data.Ways[0].SpeedForward);
        Assert.Equal(-2, data.Nodes[2].Z);
    }

    [Fact]
    public void RouteFileSurvivesARoundTrip() =>
        Assert.Equal(Fork().ToJson(), NetworkData.FromJson(Fork().ToJson()).ToJson());
}
