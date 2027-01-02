using Weltgleis.Core.Simulation;
using Weltgleis.Core.Variables;

namespace Weltgleis.Core.Tests.Simulation;

public class VariableTests
{
    private static (TrainSimulation Train, VariableRegistry Registry) Setup()
    {
        var train = TestTrains.Passenger(1);
        var registry = new VariableRegistry();
        TrainVariables.Register(registry, train);
        return (train, registry);
    }

    [Fact]
    public void EveryDriverControlCanBeChangedThroughTheRegistry()
    {
        var (train, registry) = Setup();
        foreach (var property in typeof(DriverControls).GetProperties())
        {
            var before = property.GetValue(train.Controls);
            var changes = registry.All.Where(v => v.IsWritable).Any(variable =>
            {
                var old = variable.Value;
                variable.TryWrite(old >= variable.Maximum ? variable.Minimum : variable.Maximum);
                var changed = !Equals(property.GetValue(train.Controls), before);
                variable.TryWrite(old);
                return changed;
            });
            Assert.True(changes, $"{property.Name} is not registered as a variable.");
        }
    }

    [Fact]
    public void WritingIsLimitedToTheRangeAndReadOnlyValuesStay()
    {
        var (train, registry) = Setup();
        Assert.True(registry["cab.combined_lever"].TryWrite(5));
        Assert.Equal(1, train.Controls.CombinedLever);
        Assert.False(registry["loco.speed_kmh"].TryWrite(100));
        Assert.False(registry["cab.direct_brake"].TryWrite(double.NaN));
    }

    [Fact]
    public void ADirectionNeedsATurnedKey()
    {
        var (train, registry) = Setup();
        Assert.Equal((double)DriverKey.On, registry["cab.key"].Value); // cabs without a lock are ready
        registry["cab.key"].TryWrite((double)DriverKey.Inserted);
        registry["cab.reverser"].TryWrite(1);
        Assert.Equal(0, train.Controls.Reverser);
        Assert.Equal(TractionLock.NoKey, train.TractionLock);

        registry["cab.key"].TryWrite((double)DriverKey.On);
        registry["cab.reverser"].TryWrite(1);
        Assert.Equal(1, train.Controls.Reverser);
    }

    /// <summary>Without brakes a train rolls on the slightest slope, too slowly to be seen.</summary>
    [Fact]
    public void ADirectionCanBeChosenWhileTheTrainRollsSlowly()
    {
        var train = TestTrains.Passenger(3, new UniformTrack(-0.004));
        var registry = new VariableRegistry();
        TrainVariables.Register(registry, train);
        train.Controls.Key = DriverKey.Inserted;
        train.Advance(8);
        Assert.InRange(registry["loco.speed_kmh"].Value, 0.05, 2);
        Assert.True(registry["cab.key"].TryWrite((double)DriverKey.On));
        Assert.True(registry["cab.reverser"].TryWrite(1));
        Assert.Equal(1, train.Controls.Reverser);
    }

    [Fact]
    public void WhatIsLockedSaysThatItWasTried()
    {
        var (train, registry) = Setup();
        var refused = new List<string>();
        registry.Refused += v => refused.Add(v.Name);
        train.SetSpeed(10);
        registry["cab.reverser"].TryWrite(1);
        registry["cab.sander"].TryWrite(1);
        registry["loco.speed_kmh"].TryWrite(1); // can never be written
        train.SetSpeed(0);
        train.Controls.Key = DriverKey.Out;
        registry["cab.reverser"].TryWrite(1);
        Assert.Equal(["cab.reverser", "cab.reverser"], refused);
    }

    [Fact]
    public void TheKeyIsHeldWhileADirectionIsChosenOrTheTrainMoves()
    {
        var (train, registry) = Setup();
        registry["cab.reverser"].TryWrite(1);
        Assert.False(registry["cab.key"].CanWrite);
        Assert.False(registry["cab.key"].TryWrite(0));
        registry["cab.reverser"].TryWrite(0);
        Assert.True(registry["cab.key"].CanWrite);
        train.SetSpeed(5);
        Assert.False(registry["cab.key"].TryWrite(0));
        train.SetSpeed(0);
        Assert.True(registry["cab.key"].TryWrite(0));
        Assert.Equal(DriverKey.Out, train.Controls.Key);
    }

    [Fact]
    public void NamesAreUnique()
    {
        var (train, registry) = Setup();
        Assert.Throws<ArgumentException>(() => TrainVariables.Register(registry, train));
    }
}
