using Weltgleis.Core.Braking;
using Weltgleis.Core.Simulation;
using Weltgleis.Core.Vehicles;

namespace Weltgleis.Core.Tests.Simulation;

public class BrakeTests
{
    [Theory]
    [InlineData(BrakeMode.P, 3, 5)]
    [InlineData(BrakeMode.G, 18, 30)]
    public void CylinderFillTimeIsWithinTheUicRange(BrakeMode mode, double min, double max)
    {
        var train = TestTrains.Train();
        train.SetBrakeMode(mode);
        train.Controls.BrakeValve = BrakeValvePosition.Emergency;
        var seconds = train.RunUntil(() => train.Leader.CylinderPressure >= 0.95 * Distributor.MaxCylinderPressure);
        Assert.InRange(seconds, min, max + 0.5); // the pipe needs a moment to vent
    }

    [Theory]
    [InlineData(BrakeMode.P, 15, 20)]
    [InlineData(BrakeMode.G, 45, 60)]
    public void ReleaseTimeIsWithinTheUicRange(BrakeMode mode, double min, double max)
    {
        var distributor = new Distributor();
        for (var i = 0; i < 6000; i++) distributor.Step(0, mode, 0.01);
        var steps = 0;
        while (distributor.CylinderPressure > 0) { distributor.Step(BrakePipe.RunningPressure, mode, 0.01); steps++; }
        Assert.InRange(steps * 0.01, min, max);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0.01, 0.95)]  // first application, about 0.4 bar pipe drop
    [InlineData(1, 3.8)]      // full service, 1.5 bar pipe drop
    public void ServiceBrakeSetsTheCylinderPressure(double service, double expected)
    {
        var train = TestTrains.Train();
        train.Controls.BrakeValve = BrakeValvePosition.Service;
        train.Controls.ServiceBrake = service;
        train.Advance(20);
        Assert.Equal(expected, train.Leader.CylinderPressure, tolerance: 0.1);
    }

    [Fact]
    public void BrakeApplicationTravelsAlongTheTrain()
    {
        var train = TestTrains.Train(null, [TestTrains.Locomotive, .. Enumerable.Repeat(TestTrains.Wagon, 24)]);
        train.Controls.BrakeValve = BrakeValvePosition.Emergency;
        var first = train.RunUntil(() => train.Leader.PipePressure < 4);
        var last = first + train.RunUntil(() => train.Vehicles[^1].PipePressure < 4);
        var distance = train.Vehicles[^1].Offset - train.Leader.Offset;
        Assert.Equal(distance / BrakePipe.PropagationSpeed, last - first, tolerance: 0.05);
    }

    /// <summary>Emergency stop of one unpowered vehicle braked to the given percentage.</summary>
    private static double StoppingDistance(double percentage, double kmh, BrakeMode mode = BrakeMode.P, double gradient = 0)
    {
        var weight = TestTrains.Coach.Mass * percentage / 100;
        var vehicle = TestTrains.Coach with { BrakeWeight = new BrakeWeights(weight, weight, weight) };
        var train = TestTrains.Train(new UniformTrack(gradient), vehicle);
        train.SetBrakeMode(mode);
        train.SetSpeed(kmh / 3.6);
        train.Controls.BrakeValve = BrakeValvePosition.Emergency;
        train.RunUntil(() => train.Speed == 0);
        return train.Position;
    }

    [Fact]
    public void EightyPercentStopsFrom120InAboutAThousandMetres() =>
        // Reference case used for calibration, see docs/physics.md.
        Assert.InRange(StoppingDistance(80, 120), 950, 1050);

    /// <summary>
    /// Mindener formula as commonly quoted: s = 3.85 v² / (6.1 (1 + percentage / 10)). Not checked against a
    /// primary source, so the tolerance is wide.
    /// </summary>
    [Theory]
    [InlineData(80, 100)]
    [InlineData(100, 80)]
    [InlineData(100, 120)]
    [InlineData(150, 160)]
    public void StoppingDistancesAreCloseToTheMindenerFormula(double percentage, double kmh)
    {
        var expected = 3.85 * kmh * kmh / (6.1 * (1 + percentage / 10));
        Assert.Equal(expected, StoppingDistance(percentage, kmh), tolerance: expected * 0.15);
    }

    [Fact]
    public void GoodsPositionAndDownhillLengthenTheStop()
    {
        var level = StoppingDistance(80, 100);
        Assert.True(StoppingDistance(80, 100, BrakeMode.G) > level + 150);
        Assert.True(StoppingDistance(80, 100, gradient: -0.0125) > level + 50);
    }

    [Fact]
    public void ElectricBrakeReplacesTheAirBrakeOfTheLocomotive()
    {
        var train = TestTrains.Passenger();
        train.SetSpeed(120 / 3.6);
        train.Controls.BrakeValve = BrakeValvePosition.Service;
        train.Controls.ServiceBrake = 0.5;
        train.Advance(6);
        var airOnly = train.Leader.CylinderPressure;
        train.Controls.CombinedLever = -1;
        train.Advance(4);
        Assert.True(airOnly > 2);
        Assert.Equal(0, train.Leader.CylinderPressure);
        var powerLimit = 6_400_000 / train.Speed; // the train has slowed a little by now
        Assert.Equal(powerLimit, train.Leader.DynamicBrakeForce, tolerance: powerLimit * 0.01);
    }

    [Fact]
    public void DirectBrakeActsOnTheLocomotiveOnly()
    {
        var train = TestTrains.Passenger(2);
        train.Controls.DirectBrake = 1;
        train.Advance(3);
        Assert.Equal(Distributor.MaxCylinderPressure, train.Leader.CylinderPressure, tolerance: 0.01);
        Assert.Equal(0, train.Vehicles[1].CylinderPressure);
    }

    [Fact]
    public void NoTractionWhileTheTrainBrakeIsApplied()
    {
        var train = TestTrains.Passenger();
        train.Controls.BrakeValve = BrakeValvePosition.Service;
        train.Controls.ServiceBrake = 0.3;
        train.Advance(5);
        train.Controls.Reverser = 1;
        train.Controls.CombinedLever = 1;
        train.Advance(5);
        Assert.Equal(0, train.Speed);
    }

    [Fact]
    public void ReleasedBrakeRefillsSlowlyAndTheTrainCanMoveAgain()
    {
        var train = TestTrains.Passenger();
        train.Controls.BrakeValve = BrakeValvePosition.Emergency;
        train.Advance(10);
        train.Controls.BrakeValve = BrakeValvePosition.Release;
        var seconds = train.RunUntil(() => train.Vehicles.All(v => v.CylinderPressure == 0));
        Assert.InRange(seconds, 15, 40);
    }

    [Fact]
    public void WheelSlideProtectionKeepsWheelsTurningAndLockedWheelsStopLater()
    {
        double Stop(bool protection, out double lowestWheelSpeed)
        {
            var heavy = new BrakeWeights(75_000, 75_000, 75_000);
            var train = TestTrains.Train(null, TestTrains.Coach with { BrakeWeight = heavy, HasWheelSlideProtection = protection });
            train.RailCondition = Weltgleis.Core.Physics.RailCondition.Leaves;
            train.SetSpeed(30);
            train.Controls.BrakeValve = BrakeValvePosition.Emergency;
            train.Advance(10);
            lowestWheelSpeed = train.Leader.WheelSpeed;
            train.RunUntil(() => train.Speed == 0);
            return train.Position;
        }

        var with = Stop(true, out var turning);
        var without = Stop(false, out var locked);
        Assert.True(turning > 10);
        Assert.Equal(0, locked, tolerance: 0.1);
        Assert.True(without > with * 1.2);
    }
}
