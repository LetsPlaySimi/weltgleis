using Weltgleis.Core.Network;
using Weltgleis.Core.Simulation;

namespace Weltgleis.Core.Tests.Network;

/// <summary>The Mönchengladbach - Rheydt route, real track from OpenStreetMap.</summary>
public class RealRouteTests
{
    private static readonly Lazy<TrackGraph> Graph = new(() => new TrackGraph(NetworkData.FromJson(File.ReadAllText(Repository.Route + ".json"))));

    private static RouteLine Line() => RouteLine.Between(Graph.Value);

    [Fact]
    public void RouteHasAPlausibleLengthAndNoJumpsOrKinks()
    {
        var line = Line();
        Assert.InRange(line.Destination - line.Origin, 3000, 4200);
        var last = line.PoseAt(0);
        for (var s = 1.0; s <= line.End; s++)
        {
            var pose = line.PoseAt(s);
            Assert.InRange(Math.Sqrt(Math.Pow(pose.X - last.X, 2) + Math.Pow(pose.Z - last.Z, 2)), 0.9, 1.1);
            Assert.InRange(Math.Abs(Math.IEEERemainder(pose.Heading - last.Heading, 2 * Math.PI)), 0, 0.01);
            // Nothing on a running line or at a station is tighter than a yard curve.
            Assert.True(line.CurveRadiusAt(s) > 150, $"Radius {line.CurveRadiusAt(s):0} m at {s:0} m.");
            last = pose;
        }
    }

    [Fact]
    public void SpeedLimitsAreKnownForMostOfTheRoute()
    {
        var line = Line();
        var samples = Enumerable.Range(0, (int)(line.Destination - line.Origin) / 10)
            .Select(i => line.SpeedLimitAt(line.Origin + i * 10)).ToList();
        Assert.True(samples.Count(v => v > 0) > samples.Count * 0.8);
        Assert.InRange(samples.Max() * 3.6, 60, 160);
    }

    [Fact]
    public void ATrainCanDriveFromStationToStation()
    {
        var line = Line();
        var train = new TrainSimulation([TestTrains.Locomotive, TestTrains.Coach, TestTrains.Coach], line, line.Origin + 40);
        train.Controls.Reverser = 1;
        train.Controls.CombinedLever = 1;
        train.Controls.AfbSpeed = 60 / 3.6;
        train.RunUntil(() => train.Position >= line.Destination, limit: 600);
    }

    [Fact]
    public void TheEndOfTheLineStopsTheTrain()
    {
        var line = Line();
        var train = new TrainSimulation([TestTrains.Locomotive], line, line.End - 5);
        train.SetSpeed(20);
        train.Advance(2);
        // The line ends on a slope, so without a brake it rolls back a little.
        Assert.InRange(train.Position, line.End - 0.5, line.End);
        Assert.InRange(train.Speed, -0.5, 0);
    }

    [Fact]
    public void DestinationCanBeChangedWithoutMovingTheTrain()
    {
        var line = Line();
        var front = line.Origin + 500;
        var before = line.PoseAt(front);
        var target = line.Points[line.Points.Count * 3 / 4];
        Assert.True(line.TrySetDestination(target, front));
        Assert.Equal(before, line.PoseAt(front));
        Assert.True(line.Destination > front);
    }

    [Fact]
    public void NoTractionWithoutAContactLine()
    {
        var line = new NoWire();
        var train = new TrainSimulation([TestTrains.Locomotive], line, 100);
        train.Controls.Reverser = 1;
        train.Controls.CombinedLever = 1;
        train.Advance(5);
        Assert.Equal(0, train.Speed);
    }

    private sealed record NoWire : ITrackProfile
    {
        public double GradientAt(double distance) => 0;
        public double CurveRadiusAt(double distance) => double.PositiveInfinity;
        public bool IsElectrifiedAt(double distance) => false;
    }
}
