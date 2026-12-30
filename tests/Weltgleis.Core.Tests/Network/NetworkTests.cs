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

    /// <summary>1 km straight, then half a kilometre of a curve with a corner every <paramref name="step"/> metres, then straight again.</summary>
    private static NetworkData StraightCurveStraight(double radius, double step)
    {
        var points = new List<Point> { new(-1000, 0) };
        var turn = 500 / radius;
        var count = (int)(500 / step);
        for (var i = 0; i <= count; i++)
            points.Add(new(radius * Math.Sin(turn * i / count), radius * (1 - Math.Cos(turn * i / count))));
        points.Add(points[^1] + new Point(Math.Cos(turn), Math.Sin(turn)) * 1000);
        var nodes = points.Select((p, i) => new NodeData(i + 1, p.X, p.Z)).ToArray();
        return Network(nodes, Way(1, nodes.Select(n => n.Id).ToArray()));
    }

    [Theory]
    [InlineData(800, 100)]
    [InlineData(500, 60)]
    [InlineData(2000, 125)]
    public void CurvesAreRoundBetweenFarApartPoints(double radius, double step)
    {
        var graph = new TrackGraph(StraightCurveStraight(radius, step));
        var centre = new Point(0, radius);
        var end = 500 / radius;
        for (var i = 0; i < graph.Count; i++)
        {
            var p = graph[i];
            // The straight before the curve stays straight, even though its nearest point is a kilometre away.
            if (p.X < -50) Assert.InRange(p.Z, -0.5, 0.5);
            var angle = Math.Atan2(p.X, radius - p.Z);
            if (p.X <= 0 || angle > end) continue;
            Assert.InRange((p - centre).Length - radius, -0.7, 0.7);
            // No corners: the bend is about the same everywhere inside the curve.
            if (angle * radius < 60 || (end - angle) * radius < 60 || graph.Neighbours(i).Count < 2) continue;
            var (a, b) = (graph[graph.Neighbours(i)[0]], graph[graph.Neighbours(i)[1]]);
            var bend = Point.Angle(p - a, b - p) * Math.PI / 180 / TrackGraph.Spacing;
            Assert.InRange(bend * radius, 0.7, 1.4);
        }
    }

    /// <summary>Two tracks 4 m apart from A in the west to B in the east, joined at both ends. Ways 1 (north) and 2 (south).</summary>
    private static NetworkData DoubleTrack(int north = 0, int south = 0) => Network(
        [
            new(1, -300, 0), new(2, 0, 0, Switch: true), new(3, 60, -2), new(4, 3000, -2), new(5, 3060, 0, Switch: true),
            new(6, 60, 2), new(7, 3000, 2), new(8, 3400, 0),
        ],
        Way(10, 1, 2), Way(1, 2, 3, 4, 5) with { Direction = north }, Way(2, 2, 6, 7, 5) with { Direction = south }, Way(11, 5, 8)) with
    {
        Stations = [new(1, "A", -200, 0), new(2, "B", 3300, 0)],
    };

    [Theory]
    [InlineData("A", "B", false, 2)] // eastwards the southern track is on the right
    [InlineData("B", "A", false, 1)]
    [InlineData("A", "B", true, 1)]
    [InlineData("B", "A", true, 2)]
    public void TrainsKeepToTheirSideOfTwoTracks(string from, string to, bool keepLeft, long expected)
    {
        var line = RouteLine.Between(new TrackGraph(DoubleTrack() with { From = from, To = to, KeepLeft = keepLeft }));
        Assert.Equal(expected, line.WayAt((line.Origin + line.Destination) / 2).Way.Id);
    }

    [Fact]
    public void DirectionsOnTheMapCountMoreThanTheSide()
    {
        // The northern track is for running east, the southern one for running west: left-hand running.
        var graph = new TrackGraph(DoubleTrack(north: 1, south: -1));
        Assert.True(graph.RunsOnLeft());
        var line = RouteLine.Between(graph);
        Assert.Equal(1, line.WayAt((line.Origin + line.Destination) / 2).Way.Id);
        Assert.False(new TrackGraph(DoubleTrack(north: -1, south: 1)).RunsOnLeft());
        Assert.False(new TrackGraph(DoubleTrack()).RunsOnLeft());
    }

    [Fact]
    public void ACrossingClosesBeforeTheTrainAndOpensBehindIt()
    {
        var data = StraightCurveStraight(800, 100) with
        {
            Stations = [new(1, "A", -1000, 0), new(2, "B", 1200, 600)],
            Crossings = [new CrossingData { Id = 2, Nodes = [2], Road = [[0, -40], [0, 40]], Width = 6, Barrier = "half" }],
        };
        var line = RouteLine.Between(new TrackGraph(data));
        var times = new CrossingTimes { Approach = 40, Warning = 8, Moving = 7 };
        var crossings = new LevelCrossings(line, times);
        var crossing = Assert.Single(crossings.All);
        var at = crossing.RouteDistance!.Value;
        Assert.Same(crossing, crossings.Next(at - 10));

        const double speed = 20;
        void Run(double from, double to)
        {
            for (var front = from; front < to; front += speed * 0.1) crossings.Update(front, 100, speed, 0.1);
        }
        Run(at - 900, at - 41 * speed);
        Assert.False(crossing.Warning);
        Run(at - 40 * speed, at - 34 * speed);
        Assert.True(crossing.Warning);
        Assert.Equal(0, crossing.Closed);
        Run(at - 34 * speed, at - 24 * speed);
        Assert.Equal(1, crossing.Closed, 3);
        Run(at - 24 * speed, at + 105);
        Assert.Equal(1, crossing.Closed, 3);
        Run(at + 115, at + 300);
        Assert.Equal(0, crossing.Closed, 3);
        Assert.False(crossing.Warning);
    }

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

    [Theory]
    [InlineData(0, 0, true)]
    [InlineData(400, 500, true)]    // a short gap, mostly a mistake in the map
    [InlineData(400, 700, false)]
    [InlineData(0, 100, false)]     // the train could not even start
    public void AnElectricTrainNeedsCatenaryAllTheWay(double from, double to, bool possible)
    {
        double[] places = [0, from, to, 1000];
        var nodes = places.Distinct().Select(x => new NodeData((long)x + 1, x, 0)).ToArray();
        var ways = nodes.Zip(nodes.Skip(1), (a, b) => Way(a.Id, a.Id, b.Id) with { Electrified = a.X < from || a.X >= to }).ToArray();
        var data = Network(nodes, ways) with { Stations = [new(1, "A", 0, 0), new(2, "B", 1000, 0)] };
        Assert.Equal(possible, RouteLine.Between(new TrackGraph(data)).HasCatenary());
    }
}
