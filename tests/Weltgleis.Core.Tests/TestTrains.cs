using Weltgleis.Core.Simulation;
using Weltgleis.Core.Units;
using Weltgleis.Core.Vehicles;

namespace Weltgleis.Core.Tests;

static class TestTrains
{
    public static VehicleDefinition Load(string name) => VehicleDefinition.FromJson(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "vehicles", name + ".json")));

    public static VehicleDefinition Locomotive => Load("test-locomotive");
    public static VehicleDefinition Diesel => Load("test-diesel");
    public static VehicleDefinition Coach => Load("test-coach");
    public static VehicleDefinition Wagon => Load("test-freight-wagon");

    public static TrainSimulation Train(ITrackProfile? track = null, params VehicleDefinition[] vehicles) =>
        new(vehicles.Length == 0 ? [Locomotive] : vehicles, track ?? new UniformTrack());

    public static TrainSimulation Passenger(int coaches = 6, ITrackProfile? track = null) =>
        Train(track, [Locomotive, .. Enumerable.Repeat(Coach, coaches)]);

    /// <summary>Runs until the condition holds and returns the seconds that took.</summary>
    public static double RunUntil(this TrainSimulation train, Func<bool> done, double limit = 1000)
    {
        var steps = 0;
        while (!done())
        {
            train.Advance(TrainSimulation.TimeStep);
            if (++steps * TrainSimulation.TimeStep > limit) throw new TimeoutException($"Not reached after {limit} s.");
        }
        return steps * TrainSimulation.TimeStep;
    }

    public static double Kmh(this TrainSimulation train) => SpeedConversion.ToKilometresPerHour(train.Speed);
}
