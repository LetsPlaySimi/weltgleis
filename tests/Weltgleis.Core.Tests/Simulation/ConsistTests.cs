using Weltgleis.Core.Simulation;
using Weltgleis.Core.Vehicles;

namespace Weltgleis.Core.Tests.Simulation;

public class ConsistTests
{
    private static readonly VehicleDefinition DrivingTrailer = TestTrains.Coach with { Cabs = Cabs.Front };

    private static Consist Of(params CoupledVehicle[] vehicles) => new(vehicles);

    [Fact]
    public void ATrainNeedsADriveAndACabInFront()
    {
        CoupledVehicle loco = new(TestTrains.Locomotive), coach = new(TestTrains.Coach), trailer = new(DrivingTrailer);
        Assert.Equal(ConsistProblem.Empty, Of().Problem);
        Assert.Null(Of(loco, coach).Problem);
        Assert.Null(Of(loco with { Turned = true }, coach).Problem);
        Assert.Equal(ConsistProblem.NoCabInFront, Of(coach, loco).Problem);
        Assert.Null(Of(trailer, coach, loco).Problem);
        Assert.Equal(ConsistProblem.NoCabInFront, Of(trailer with { Turned = true }, coach, loco).Problem);
        Assert.Equal(ConsistProblem.NoDrive, Of(trailer, coach).Problem);
        Assert.Equal(ConsistProblem.TooManyVehicles, Of([loco, .. Enumerable.Repeat(coach, Consist.MostVehicles)]).Problem);
    }

    [Fact]
    public void TheSlowestVehicleSetsTheSpeed()
    {
        CoupledVehicle loco = new(TestTrains.Locomotive), wagon = new(TestTrains.Wagon);
        Assert.Equal(TestTrains.Locomotive.Drive!.MaxSpeed, Of(loco).MaxSpeed);
        Assert.Equal(TestTrains.Wagon.MaxSpeed, Of(loco, wagon).MaxSpeed);
        Assert.Null(Of().MaxSpeed);
        Assert.True(Of(loco, wagon).NeedsCatenary);
        Assert.False(Of(loco, new(TestTrains.Diesel)).NeedsCatenary);
        Assert.False(Of(wagon).NeedsCatenary);
    }

    private static TrainSimulation Pulling(ITrackProfile? track, params VehicleDefinition[] vehicles)
    {
        var train = TestTrains.Train(track, vehicles);
        train.Controls.Reverser = 1;
        train.Controls.CombinedLever = 1;
        train.Advance(6);
        return train;
    }

    [Fact]
    public void TwoLocomotivesPullTwiceAsHard()
    {
        var (one, two) = (Pulling(null, TestTrains.Locomotive, TestTrains.Coach), Pulling(null, TestTrains.Locomotive, TestTrains.Coach, TestTrains.Locomotive));
        Assert.Equal(320_000, one.TractiveForce, tolerance: 1000);
        Assert.Equal(640_000, two.TractiveForce, tolerance: 2000);
        two.Controls.CombinedLever = -1;
        two.SetSpeed(40);
        two.Advance(8);
        Assert.Equal(two.Vehicles[0].DynamicBrakeForce, two.Vehicles[2].DynamicBrakeForce, tolerance: 1);
        Assert.InRange(two.DynamicBrakeForce, 300_000, 480_000);
    }

    [Fact]
    public void TheLocomotivePushesBehindADrivingTrailer()
    {
        var train = Pulling(null, DrivingTrailer, TestTrains.Coach, TestTrains.Locomotive);
        Assert.Equal(TractionLock.None, train.TractionLock);
        Assert.Same(train.Vehicles[2], train.Motor);
        Assert.Equal(0, train.Leader.TractiveForce);
        Assert.True(train.Speed > 3);
        Assert.Equal(TractionLock.NoDrive, TestTrains.Train(null, DrivingTrailer).TractionLock);
    }

    /// <summary>The overhead line ends at a place.</summary>
    private sealed class WireUntil(double end) : ITrackProfile
    {
        public double GradientAt(double distance) => 0;
        public double CurveRadiusAt(double distance) => double.PositiveInfinity;
        public bool IsElectrifiedAt(double distance) => distance < end;
    }

    [Fact]
    public void OnlyLocomotivesUnderTheWirePull()
    {
        // The front of the train is at 0, so the first locomotive stands from -19 to 0.
        var train = Pulling(new WireUntil(-15), TestTrains.Locomotive, TestTrains.Coach, TestTrains.Locomotive);
        Assert.Equal(0, train.Vehicles[0].TractiveForce);
        Assert.True(train.Vehicles[2].TractiveForce > 300_000);
        Assert.Equal(TractionLock.NoCatenary, TestTrains.Train(new WireUntil(-15), TestTrains.Locomotive).TractionLock);
    }
}
