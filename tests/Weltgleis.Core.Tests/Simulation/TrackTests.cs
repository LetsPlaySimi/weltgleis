using Weltgleis.Core.Simulation;
using Weltgleis.Core.Track;
using Weltgleis.Core.Variables;

namespace Weltgleis.Core.Tests.Simulation;

public class TrackTests
{
    [Fact]
    public void QuarterCircleEndsWhereGeometrySays()
    {
        var path = new TrackPath(0, default, [new Segment(100 * Math.PI / 2, Radius: 100)]);
        Assert.Equal(-100, path.End.X, 6); // turned left
        Assert.Equal(-100, path.End.Z, 6);
        Assert.Equal(Math.PI / 2, path.End.Heading, 6);
    }

    [Fact]
    public void TestTrackIsContinuous()
    {
        var track = TrackLayout.TestTrack();
        foreach (var diverging in new[] { false, true })
        {
            Assert.True(track.TrySetSwitch(diverging, 0));
            var last = track.PoseAt(0);
            for (var s = 1.0; s <= track.End; s++)
            {
                var pose = track.PoseAt(s);
                Assert.InRange(Math.Sqrt(Math.Pow(pose.X - last.X, 2) + Math.Pow(pose.Z - last.Z, 2)), 0.99, 1.01);
                Assert.InRange(Math.Abs(pose.Y - last.Y), 0, 0.03);
                last = pose;
            }
        }
    }

    [Fact]
    public void SwitchIsLockedOnceTheTrainReachesIt()
    {
        var track = TrackLayout.TestTrack();
        Assert.False(track.TrySetSwitch(true, track.SwitchPosition + 1));
        Assert.False(track.SwitchDiverging);
    }

    [Fact]
    public void BufferStopKeepsTheTrainOnTheLine()
    {
        var track = TrackLayout.TestTrack();
        var train = new TrainSimulation([TestTrains.Locomotive], track, track.End - 5);
        train.SetSpeed(20);
        train.Advance(2);
        Assert.Equal(track.End, train.Position);
        Assert.Equal(0, train.Speed);
    }

    [Fact]
    public void ReverserIsLockedWhileMoving()
    {
        var train = TestTrains.Train();
        var registry = new VariableRegistry();
        TrainVariables.Register(registry, train);
        Assert.True(registry["cab.reverser"].TryWrite(1));
        train.SetSpeed(10);
        Assert.False(registry["cab.reverser"].TryWrite(-1));
        Assert.Equal(1, train.Controls.Reverser);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0.025)]
    [InlineData(-0.025)]
    public void AfbHoldsTheSelectedSpeed(double gradient)
    {
        var train = TestTrains.Passenger(3, new UniformTrack(gradient));
        train.Controls.Reverser = 1;
        train.Controls.CombinedLever = 1;
        train.Controls.AfbSpeed = 60 / 3.6;
        train.Advance(120);
        for (var i = 0; i < 100; i++)
        {
            train.Advance(0.5);
            Assert.InRange(train.Kmh(), 56, 63);
        }
    }
}
