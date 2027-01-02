using Weltgleis.Core.Braking;
using Weltgleis.Core.Simulation;
using Weltgleis.Core.Variables;
using Weltgleis.Core.Vehicles;

namespace Weltgleis.Core.Tests.Simulation;

/// <summary>Doors, main switch, compressed air, horn and wipers.</summary>
public class EquipmentTests
{
    private static (TrainSimulation Train, VariableRegistry Registry) Setup(params VehicleDefinition[] vehicles)
    {
        var train = vehicles.Length == 0 ? TestTrains.Passenger(3) : TestTrains.Train(null, vehicles);
        var registry = new VariableRegistry();
        TrainVariables.Register(registry, train);
        return (train, registry);
    }

    private static void Pull(TrainSimulation train)
    {
        train.Controls.Reverser = 1;
        train.Controls.CombinedLever = 1;
    }

    // ---- Doors

    [Fact]
    public void PassengersOpenReleasedDoorsAndTheDriverClosesThem()
    {
        var (train, registry) = Setup();
        Assert.True(registry["train.doors.locked"].Value == 1);
        Assert.True(registry["cab.doors.release_right"].TryWrite(1));
        var opened = train.RunUntil(() => train.Vehicles.Skip(1).All(v => v.DoorsRight!.Position == 1), 10);
        Assert.InRange(opened, 2.5, 5); // the door itself and up to 2.3 s until somebody wants out
        Assert.Equal(1, registry["train.doors.right"].Value);
        Assert.Equal(0, registry["train.doors.left"].Value);
        Assert.Null(train.Leader.DoorsRight);

        registry["cab.doors.close"].TryWrite(1);
        registry["cab.doors.close"].TryWrite(0);
        Assert.Equal(0, registry["cab.doors.release_right"].Value);
        Assert.Equal(3, train.RunUntil(() => train.DoorsLocked, 10), tolerance: 0.05);
    }

    [Fact]
    public void TheDriverOpensReleasedDoorsAtOnce()
    {
        var (train, _) = Setup();
        train.Controls.OpenDoors = true;
        train.Advance(1);
        Assert.True(train.DoorsLocked); // nothing is released
        train.Controls.ReleaseDoorsLeft = true;
        train.Advance(2.51);
        Assert.All(train.Vehicles.Skip(1), v => Assert.Equal(1, v.DoorsLeft!.Position, tolerance: 1e-6));
    }

    /// <summary>As regulation (EU) 1302/2014, 4.2.5.5.7, asks for: traction only when all doors are closed and locked.</summary>
    [Fact]
    public void OpenOrReleasedDoorsKeepTheTrainFromPulling()
    {
        var (train, _) = Setup();
        train.Controls.ReleaseDoorsLeft = true;
        Pull(train);
        train.Advance(0.1); // released, but still closed
        Assert.Equal(TractionLock.Doors, train.TractionLock);
        train.Advance(5);
        Assert.Equal(0, train.Speed);
        train.Controls.CloseDoors = true;
        train.Advance(2.9);
        Assert.Equal(TractionLock.Doors, train.TractionLock);
        Assert.Equal(0, train.Speed);
        train.Advance(2);
        Assert.Equal(TractionLock.None, train.TractionLock);
        Assert.True(train.Speed > 0);
    }

    [Fact]
    public void DoorsAreOnlyReleasedAtAStandstillAndCloseWhenTheTrainRolls()
    {
        var (train, registry) = Setup();
        train.SetSpeed(10);
        Assert.False(registry["cab.doors.release_left"].TryWrite(1));
        train.SetSpeed(0);
        registry["cab.doors.release_left"].TryWrite(1);
        train.Advance(6);
        train.SetSpeed(2);
        Assert.True(registry["cab.doors.release_left"].CanWrite); // to take it back
        train.Advance(3.1);
        Assert.True(train.DoorsLocked);
    }

    [Fact]
    public void OneSwitchCanReleaseBothSides()
    {
        var (train, registry) = Setup();
        foreach (var (value, left, right) in new[] { (1, true, false), (3, true, true), (2, false, true), (0, false, false) })
        {
            Assert.True(registry["cab.doors.release"].TryWrite(value));
            Assert.Equal((left, right), (train.Controls.ReleaseDoorsLeft, train.Controls.ReleaseDoorsRight));
            Assert.Equal(value, registry["cab.doors.release"].Value);
        }
    }

    [Fact]
    public void ATrainWithoutPassengersHasNoDoors()
    {
        var (train, registry) = Setup(TestTrains.Locomotive, TestTrains.Wagon);
        Assert.False(registry["cab.doors.release_left"].TryWrite(1));
        train.Controls.ReleaseDoorsLeft = true;
        Pull(train);
        train.Advance(2);
        Assert.True(train.Speed > 0);
    }

    // ---- Main switch

    [Fact]
    public void WithoutTheMainSwitchNothingPullsOrBrakesElectrically()
    {
        var (train, registry) = Setup();
        Pull(train);
        train.Advance(20);
        Assert.True(train.TractiveForce > 0);
        registry["cab.main_switch"].TryWrite(0);
        train.Advance(0.02);
        Assert.Equal(0, train.TractiveForce);
        Assert.Equal(TractionLock.MainSwitch, train.TractionLock);

        train.Controls.CombinedLever = -1;
        train.Advance(5);
        Assert.Equal(0, train.DynamicBrakeForce);
        registry["cab.main_switch"].TryWrite(1);
        train.Advance(5);
        Assert.True(train.DynamicBrakeForce > 0);
    }

    [Fact]
    public void AirTakesOverWhenTheElectricBrakeFails()
    {
        var (train, _) = Setup();
        train.SetSpeed(30);
        train.Controls.BrakeValve = BrakeValvePosition.Service;
        train.Controls.ServiceBrake = 0.5;
        train.Controls.CombinedLever = -1;
        train.Advance(6);
        Assert.Equal(0, train.Leader.CylinderPressure);
        train.Controls.MainSwitch = false;
        train.Advance(0.1);
        Assert.True(train.Leader.CylinderPressure > 2);
    }

    [Fact]
    public void ADieselLocomotiveHasNoMainSwitch()
    {
        var (train, registry) = Setup(TestTrains.Diesel, TestTrains.Coach);
        Assert.False(registry["cab.main_switch"].TryWrite(0));
        train.Controls.MainSwitch = false;
        Pull(train);
        train.Advance(5);
        Assert.True(train.Speed > 0);
    }

    // ---- Air

    [Fact]
    public void TheCompressorRunsBetweenTwoPressures()
    {
        var (train, registry) = Setup();
        double Pressure() => registry["train.main_reservoir_pressure"].Value;
        Assert.InRange(Pressure(), 8.5, 10);
        train.Advance(10);
        Assert.Equal(0, registry["train.compressor"].Value);

        train.Controls.BrakeValve = BrakeValvePosition.Emergency;
        train.Advance(5);
        train.Controls.BrakeValve = BrakeValvePosition.Release;
        train.RunUntil(() => registry["train.compressor"].Value == 1, 60);
        Assert.InRange(Pressure(), 8.4, 8.5);
        train.RunUntil(() => registry["train.compressor"].Value == 0, 120);
        Assert.InRange(Pressure(), 10, 10.1);
    }

    /// <summary>1.5 bar in 800 l are 1200 l, for which 2400 l/min need 30 s.</summary>
    [Fact]
    public void FillingTheReservoirTakesAsLongAsItsVolumeSays()
    {
        var (train, _) = Setup(TestTrains.Locomotive);
        train.Controls.Compressor = false;
        train.Controls.HornLow = true;
        train.RunUntil(() => train.Air.Pressure < 8.5, 60);
        train.Controls.HornLow = false;
        train.Controls.Compressor = true;
        Assert.Equal(30, train.RunUntil(() => train.Air.Pressure >= 10, 60), tolerance: 1.5); // it has to get going
    }

    /// <summary>A Makrofon of 370 Hz needs 1042.3 l/min at 8 bar (data sheet by Zöllner).</summary>
    [Fact]
    public void TheHornUsesAirAndFallsSilentWithoutIt()
    {
        var (train, registry) = Setup(TestTrains.Locomotive);
        train.Controls.MainSwitch = false; // no compressor
        var before = train.Air.Pressure;
        registry["cab.horn.low"].TryWrite(1);
        train.Advance(60);
        Assert.Equal(1042.3 / 800, before - train.Air.Pressure, tolerance: 0.01);
        Assert.True(train.HornLowSounds);
        Assert.False(train.HornHighSounds);
        train.RunUntil(() => !train.HornLowSounds, 300);
        Assert.Equal(5, train.Air.Pressure, tolerance: 0.01);
    }

    [Fact]
    public void WithoutAirTheBrakePipeCannotBeFilled()
    {
        var pipe = new BrakePipe(100, 0.01);
        for (var i = 0; i < 500; i++) pipe.Step(BrakeValvePosition.Emergency, 0);
        for (var i = 0; i < 10_000; i++) pipe.Step(BrakeValvePosition.Release, 0, supply: 3);
        Assert.Equal(3, pipe.FrontPressure);
        Assert.Equal(1, pipe.Step(BrakeValvePosition.Emergency, 0, supply: 1) + 1); // lets out, uses nothing
    }

    /// <summary>The air supply must not be noticed by somebody who drives as usual, not even with the longest train.</summary>
    [Fact]
    public void OrdinaryBrakingIsAsItWasWithEndlessAir()
    {
        var (train, _) = Setup([TestTrains.Locomotive, .. Enumerable.Repeat(TestTrains.Wagon, 39)]);
        var endless = new BrakePipe(train.Length, TrainSimulation.TimeStep);
        train.SetSpeed(20);
        foreach (var (valve, service, seconds) in new[]
        {
            (BrakeValvePosition.Service, 0.5, 20), (BrakeValvePosition.Running, 0, 60), (BrakeValvePosition.Service, 1, 30),
            (BrakeValvePosition.Release, 0, 40), (BrakeValvePosition.Emergency, 0, 20), (BrakeValvePosition.Release, 0, 60),
            (BrakeValvePosition.Emergency, 0, 20), (BrakeValvePosition.Running, 0, 60),
        })
        {
            (train.Controls.BrakeValve, train.Controls.ServiceBrake) = (valve, service);
            for (var i = 0; i < seconds * 100; i++)
            {
                train.Advance(TrainSimulation.TimeStep);
                endless.Step(valve, service);
                Assert.Equal(endless.PressureAt(train.Leader.Offset), train.Leader.PipePressure);
            }
        }
    }

    // ---- Wipers

    [Fact]
    public void WipersPauseAndAlwaysFinish()
    {
        var (train, registry) = Setup();
        int WipesIn(WiperMode mode, double seconds)
        {
            registry["cab.wiper"].TryWrite((double)mode);
            var wipes = 0;
            var before = train.Wiper.Phase;
            for (var t = 0.0; t < seconds; t += 0.01)
            {
                train.Advance(0.01);
                if (train.Wiper.Phase < before) wipes++;
                before = train.Wiper.Phase;
            }
            return wipes;
        }

        Assert.Equal(0, WipesIn(WiperMode.Off, 10));
        Assert.Equal(8, WipesIn(WiperMode.Interval, 60));
        Assert.InRange(WipesIn(WiperMode.Slow, 60), 23, 25);
        Assert.InRange(WipesIn(WiperMode.Fast, 60), 32, 34);
        WipesIn(WiperMode.Off, 0.3);
        Assert.InRange(WipesIn(WiperMode.Off, 10), 0, 1);
        Assert.Equal(0, registry["cab.wiper.position"].Value);
    }
}
