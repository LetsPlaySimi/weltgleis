using Weltgleis.Core.Simulation;
using Weltgleis.Core.Track;
using Weltgleis.Core.Variables;

namespace Weltgleis.Core.Tests.Simulation;

public class TrackTests
{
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
