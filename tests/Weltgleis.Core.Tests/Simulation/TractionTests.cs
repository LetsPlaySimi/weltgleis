using Weltgleis.Core.Physics;
using Weltgleis.Core.Simulation;
using Weltgleis.Core.Vehicles;

namespace Weltgleis.Core.Tests.Simulation;

public class TractionTests
{
    private static TrainSimulation Driving(params VehicleDefinition[] vehicles)
    {
        var train = TestTrains.Train(null, vehicles);
        train.Controls.Reverser = 1;
        train.Controls.CombinedLever = 1;
        return train;
    }

    [Theory]
    [InlineData(5, 320_000)]    // force limit
    [InlineData(72, 320_000)]   // 6.4 MW / 320 kN = 20 m/s: the knee
    [InlineData(144, 160_000)]  // power limit: half the force at twice that speed
    public void ForceIsLimitedByForceThenPower(double kmh, double expected)
    {
        var train = Driving();
        for (var i = 0; i < 600; i++) { train.SetSpeed(kmh / 3.6); train.Advance(0.01); }
        Assert.Equal(expected, train.Leader.TractiveForce, tolerance: expected * 0.01);
    }

    [Fact]
    public void ForceBuildsUpGradually()
    {
        var train = Driving();
        train.Advance(1);
        Assert.InRange(train.Leader.TractiveForce, 75_000, 85_000);
    }

    [Fact]
    public void AccelerationAtConstantPowerMatchesTheEnergyBalance()
    {
        var frictionless = TestTrains.Locomotive with { Resistance = new(0, 0, 0) };
        var train = Driving(frictionless);
        train.RunUntil(() => train.Kmh() >= 100);
        var seconds = train.RunUntil(() => train.Kmh() >= 160);
        // t = m_eff (v2² - v1²) / (2 P)
        var expected = 90_000 * 1.2 * (Math.Pow(160 / 3.6, 2) - Math.Pow(100 / 3.6, 2)) / (2 * 6_400_000);
        Assert.Equal(expected, seconds, tolerance: expected * 0.02);
    }

    [Fact]
    public void PassengerTrainReachesLineSpeedInAPlausibleTime()
    {
        // No published reference; the band guards against gross errors.
        var train = TestTrains.Passenger();
        train.Controls.Reverser = 1;
        train.Controls.CombinedLever = 1;
        Assert.InRange(train.RunUntil(() => train.Kmh() >= 160), 70, 120);
    }

    [Theory]
    [InlineData(0, 0.3315)]
    [InlineData(100, 0.2131)]
    public void AdhesionFollowsCurtiusAndKniffler(double kmh, double expected) =>
        Assert.Equal(expected, Adhesion.CurtiusKniffler(kmh / 3.6), tolerance: 0.001);

    [Fact]
    public void DryRailStartsAtFullForceWithoutSlip()
    {
        var train = Driving();
        train.Advance(5);
        Assert.False(train.Leader.IsSlipping);
        Assert.True(train.Leader.TractiveForce > 315_000);
    }

    [Fact]
    public void SlipProtectionHoldsTheForceBelowTheAdhesionLimitOnLeaves()
    {
        var train = Driving();
        train.RailCondition = RailCondition.Leaves;
        train.Advance(5);
        Assert.True(train.Leader.IsSlipping);
        Assert.InRange(train.Leader.TractiveForce, 120_000, 160_000); // depends on the speed reached
        Assert.Equal(train.Speed, train.Leader.WheelSpeed, tolerance: 0.5);
    }

    [Fact]
    public void UnprotectedWheelsSpinAndPullLess()
    {
        var unprotected = Driving(TestTrains.Locomotive with { HasWheelSlipProtection = false });
        var protectedTrain = Driving();
        unprotected.RailCondition = protectedTrain.RailCondition = RailCondition.Leaves;
        unprotected.Advance(5);
        protectedTrain.Advance(5);
        Assert.True(unprotected.Leader.WheelSpeed > unprotected.Speed + 3);
        Assert.True(unprotected.Speed < protectedTrain.Speed);
    }

    [Fact]
    public void SandImprovesTractionOnLeaves()
    {
        var plain = Driving();
        var sanded = Driving();
        plain.RailCondition = sanded.RailCondition = RailCondition.Leaves;
        sanded.Controls.Sander = true;
        plain.Advance(10);
        sanded.Advance(10);
        Assert.True(sanded.Speed > plain.Speed * 1.3);
    }

    [Theory]
    [InlineData(355, 2.1667)]  // 650 / (355 - 55)
    [InlineData(230, 2.5)]     // 500 / (230 - 30)
    public void CurveResistanceFollowsRoeckl(double radius, double permille) =>
        Assert.Equal(permille, Resistance.Curve(1000, radius) / (1000 * Resistance.Gravity) * 1000, tolerance: 0.001);

    [Fact]
    public void TrainRollsDownAGradientUnlessTheParkingBrakeHolds()
    {
        var free = TestTrains.Train(new UniformTrack(Gradient: 0.01));
        var parked = TestTrains.Train(new UniformTrack(Gradient: 0.01));
        parked.Controls.ParkingBrake = true;
        free.Advance(30);
        parked.Advance(30);
        Assert.True(free.Position < -10);
        Assert.Equal(0, parked.Speed);
        Assert.Equal(0, parked.Position);
    }

    [Fact]
    public void ReverserDrivesBackwardsAndNeutralDoesNotDrive()
    {
        var back = Driving();
        back.Controls.Reverser = -1;
        var neutral = Driving();
        neutral.Controls.Reverser = 0;
        back.Advance(5);
        neutral.Advance(5);
        Assert.True(back.Speed < -1);
        Assert.Equal(0, neutral.Speed);
    }

    [Fact]
    public void ResultDoesNotDependOnTheFrameRate()
    {
        var fine = Driving();
        var coarse = Driving();
        for (var i = 0; i < 2000; i++) fine.Advance(0.005);
        for (var i = 0; i < 300; i++) coarse.Advance(1.0 / 30);
        Assert.Equal(fine.Position, coarse.Position, tolerance: 0.5);
    }

    [Fact]
    public void ElectricBrakeSlowsTheTrainWhenDrivingBackwards()
    {
        var train = Driving();
        train.Controls.Reverser = -1;
        train.SetSpeed(-20);
        train.Controls.CombinedLever = -1;
        train.Advance(5);
        Assert.Equal(0, train.Leader.TractiveForce);
        Assert.InRange(train.Speed, -15, -5);
    }

    [Fact]
    public void GrippingWheelsTurnAsFastAsTheTrainMoves()
    {
        var train = Driving();
        train.Advance(8);
        Assert.Equal(train.Speed, train.Leader.WheelSpeed, tolerance: 0.05);
    }

    private sealed class NoWire : ITrackProfile
    {
        public double GradientAt(double distance) => 0;
        public double CurveRadiusAt(double distance) => double.PositiveInfinity;
        public bool IsElectrifiedAt(double distance) => false;
    }

    [Fact]
    public void WithoutCatenaryOnlyTheDieselPulls()
    {
        TrainSimulation Start(VehicleDefinition locomotive)
        {
            var train = TestTrains.Train(new NoWire(), locomotive);
            train.Controls.Reverser = 1;
            train.Controls.CombinedLever = 1;
            train.Advance(10);
            return train;
        }
        var (electric, diesel) = (Start(TestTrains.Locomotive), Start(TestTrains.Diesel));
        Assert.Equal((0.0, TractionLock.NoCatenary), (electric.Speed, electric.TractionLock));
        Assert.Equal(TractionLock.None, diesel.TractionLock);
        Assert.True(diesel.Speed > 10);
    }

    [Fact]
    public void TheDieselReachesItsKneeWhereForceMeetsPower()
    {
        // 1900 kW / 300 kN = 6.33 m/s; at 160 km/h 42.8 kN are left.
        foreach (var (kmh, expected) in new[] { (10.0, 300_000.0), (22.7, 300_000), (159, 1_900_000 / (159 / 3.6)) })
        {
            var train = Driving(TestTrains.Diesel);
            for (var i = 0; i < 700; i++) { train.SetSpeed(kmh / 3.6); train.Advance(0.01); }
            Assert.Equal(expected, train.Leader.TractiveForce, tolerance: expected * 0.01);
        }
    }

    [Fact]
    public void TellsWhatLocksTheTraction()
    {
        var train = Driving();
        train.Advance(1);
        Assert.Equal(TractionLock.None, train.TractionLock);
        train.Controls.Reverser = 0;
        Assert.Equal(TractionLock.NeutralDirection, train.TractionLock);
        train.Controls.BrakeValve = Weltgleis.Core.Braking.BrakeValvePosition.Emergency;
        train.Advance(3);
        Assert.Equal(TractionLock.TrainBrake, train.TractionLock);
        train.Controls.ParkingBrake = true;
        Assert.Equal(TractionLock.ParkingBrake, train.TractionLock);
    }
}
