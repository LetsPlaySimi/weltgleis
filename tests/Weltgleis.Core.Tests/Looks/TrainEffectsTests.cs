using Weltgleis.Core.Looks;
using Weltgleis.Core.Simulation;

namespace Weltgleis.Core.Tests.Looks;

public class TrainEffectsTests
{
    private static TrainEffects Of(TrainSimulation train, int vehicle = 0) => TrainEffects.Of(train.Vehicles[vehicle], train.Speed);

    [Fact]
    public void A_parked_train_gives_off_nothing()
    {
        Assert.Equal(default, Of(TestTrains.Train(null, TestTrains.Locomotive, TestTrains.Coach)));
        Assert.Equal(default, Of(TestTrains.Train(null, TestTrains.Diesel)));
    }

    [Fact]
    public void The_load_of_an_engine_follows_the_lever()
    {
        var train = TestTrains.Train(null, TestTrains.Diesel, TestTrains.Coach);
        Assert.Equal(0, TrainEffects.LoadOf(train.Vehicles[0], train.Speed));
        train.Controls.Reverser = 1;
        train.Controls.CombinedLever = 1;
        train.Advance(20);
        Assert.InRange(TrainEffects.LoadOf(train.Vehicles[0], train.Speed), 0.3, 1);
        Assert.Equal(0, TrainEffects.LoadOf(train.Vehicles[1], train.Speed));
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
    public void Only_electric_vehicles_take_power_from_a_wire_or_give_it_back()
    {
        var train = TestTrains.Train(null, TestTrains.Locomotive, TestTrains.Diesel);
        train.SetSpeed(25);
        Assert.Equal(0, TrainEffects.WirePowerOf(train.Vehicles[0], train.Speed));
        train.Controls.Reverser = 1;
        train.Controls.CombinedLever = 1;
        train.Advance(8);
        Assert.True(TrainEffects.WirePowerOf(train.Vehicles[0], train.Speed) > 1e6);
        Assert.Equal(0, TrainEffects.WirePowerOf(train.Vehicles[1], train.Speed));
        train.Controls.CombinedLever = -1;
        train.Advance(10);
        Assert.True(TrainEffects.WirePowerOf(train.Vehicles[0], train.Speed) > 1e6);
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
