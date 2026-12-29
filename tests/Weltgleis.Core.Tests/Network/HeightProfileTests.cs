using Weltgleis.Core.Network;

namespace Weltgleis.Core.Tests.Network;

public class HeightProfileTests
{
    /// <summary>
    /// 1200 m of track heading east whose ground rises 10 per mille. In the middle is a bridge over a valley,
    /// and further on an underpass that the map does not show.
    /// </summary>
    private static TrackGraph Graph()
    {
        static double?[] Ground(double from, double to, Func<double, double> height) =>
            Enumerable.Range(0, (int)((to - from) / 5) + 1).Select(i => (double?)height(from + i * 5)).ToArray();
        static double Land(double x) => 50 + 0.01 * x - (x is > 850 and < 870 ? 6 : 0);

        return new TrackGraph(new NetworkData
        {
            Format = 1,
            Name = "Test",
            Attribution = "none",
            OriginLatitude = 0,
            OriginLongitude = 0,
            From = "A",
            To = "B",
            OriginHeight = 50,
            Stations = [],
            Nodes = [new(1, 0, 0), new(2, 500, 0), new(3, 600, 0), new(4, 1200, 0)],
            Ways =
            [
                new() { Id = 1, Nodes = [1, 2], Ground = Ground(0, 500, Land) },
                new() { Id = 2, Nodes = [2, 3], Bridge = true, Ground = Ground(500, 600, x => Land(x) - 8) },
                new() { Id = 3, Nodes = [3, 4], Ground = Ground(600, 1200, Land) },
            ],
        });
    }

    [Fact]
    public void RailsCrossValleysAndUnderpassesOnAnEvenGradient()
    {
        var graph = Graph();
        for (var i = 0; i < graph.Count; i++)
            Assert.Equal(0.01 * graph[i].X, graph.Height(i), tolerance: 0.3);
    }

    [Fact]
    public void WithoutHeightsTheTrackIsFlat()
    {
        var data = Graph().Data;
        var flat = new TrackGraph(data with { Ways = data.Ways.Select(w => w with { Ground = null }).ToArray() });
        Assert.All(Enumerable.Range(0, flat.Count), i => Assert.Equal(0, flat.Height(i)));
    }
}
