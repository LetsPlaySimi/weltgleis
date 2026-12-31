using Weltgleis.Core.Looks;
using Weltgleis.Core.Simulation;

namespace Weltgleis.Core.Tests.Looks;

public class TrainEffectsTests
{
    private static TrainEffects Of(TrainSimulation train, int vehicle = 0, bool electrified = true, bool running = true) =>
        TrainEffects.Of(train.Vehicles[vehicle], train.Speed, electrified, running);

    [Fact]
    public void A_parked_train_gives_off_nothing_but_the_smoke_of_its_engine()
    {
        Assert.Equal(default, Of(TestTrains.Train(null, TestTrains.Locomotive, TestTrains.Coach)));
        var diesel = Of(TestTrains.Train(null, TestTrains.Diesel));
        Assert.InRange(diesel.Exhaust, 0.01, 0.2);
        Assert.Equal(diesel with { Exhaust = 0 }, default);
        Assert.Equal(default, Of(TestTrains.Train(null, TestTrains.Diesel), running: false));
    }

    [Fact]
    public void A_diesel_smokes_more_the_harder_it_works()
    {
        var train = TestTrains.Train(null, TestTrains.Diesel, TestTrains.Coach);
        var idle = Of(train).Exhaust;
        train.Controls.Reverser = 1;
        train.Controls.CombinedLever = 1;
        train.Advance(20);
        Assert.True(Of(train).Exhaust > 3 * idle);
        Assert.Equal(0, Of(train, 1).Exhaust);
    }

    [Fact]
    public void Brakes_make_dust_only_while_the_wheels_turn()
    {
        var train = TestTrains.Train(null, TestTrains.Locomotive, TestTrains.Coach);
        train.SetSpeed(30);
        Assert.Equal(0, Of(train, 1).BrakeDust);
        train.Controls.BrakeLever = 1;
        train.Advance(6);
        Assert.True(Of(train, 1).BrakeDust > 0.1);
        train.SetSpeed(0);
        Assert.Equal(0, Of(train, 1).BrakeDust);
    }

    [Fact]
    public void The_pantograph_sparks_only_under_a_wire_and_with_power()
    {
        var train = TestTrains.Train(null, TestTrains.Locomotive);
        train.Controls.Reverser = 1;
        train.Controls.CombinedLever = 1;
        train.SetSpeed(25);
        train.Advance(8);
        Assert.True(Of(train).ContactSparks > 0);
        Assert.Equal(0, Of(train, electrified: false).ContactSparks);
    }

    [Fact]
    public void The_wake_grows_with_the_speed()
    {
        var train = TestTrains.Train(null, TestTrains.Coach);
        train.SetSpeed(5);
        Assert.Equal(0, Of(train).Wake);
        train.SetSpeed(20);
        var slow = Of(train).Wake;
        train.SetSpeed(40);
        Assert.True(Of(train).Wake > slow && slow > 0);
    }
}
