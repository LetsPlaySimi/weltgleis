using Weltgleis.Core.Network;
using Weltgleis.Core.Protection;
using Weltgleis.Core.Signalling;
using Weltgleis.Core.Timetables;
using Weltgleis.Core.Track;
using Weltgleis.Core.Variables;
using Weltgleis.Core.Vehicles;

namespace Weltgleis.Core.Simulation;

/// <summary>Publishes what the game knows besides train and line.</summary>
public static class WorldVariables
{
    /// <param name="timeOfDay">Seconds since midnight.</param>
    /// <param name="downloading">Whether something is being downloaded in the background, and how far it is from 0 to 1.</param>
    public static void Register(VariableRegistry registry, Func<double> timeOfDay, Func<bool> downloading, Func<double> progress)
    {
        registry.Add(new Variable("world.time_of_day", VariableKind.Number, "s", timeOfDay));
        registry.Add(new Variable("world.download.active", VariableKind.Switch, "", () => downloading() ? 1 : 0));
        registry.Add(new Variable("world.download.progress", VariableKind.Number, "", progress));
    }

    /// <summary>All variables that exist on every line, connected to a train that never moves. For checking descriptions of cabs.</summary>
    /// <param name="protections">Train protection systems that add their own.</param>
    public static VariableRegistry Example(params ReadOnlySpan<Func<TrainSimulation, ITrainProtection>> protections)
    {
        var nodes = Enumerable.Range(0, 100).Select(i => new NodeData(i + 1, 0, -20 * i)).ToArray();
        var graph = new TrackGraph(new NetworkData
        {
            Format = NetworkData.CurrentFormat,
            Name = "Example",
            Attribution = "",
            OriginLatitude = 0,
            OriginLongitude = 0,
            From = "A",
            To = "B",
            Nodes = nodes,
            Ways = [new() { Id = 1, Nodes = [.. nodes.Select(n => n.Id)], Electrified = true }],
            Stations = [new(1, "A", 0, -400), new(2, "B", 0, -1500)],
        });
        var line = RouteLine.Between(graph);
        var vehicle = new VehicleDefinition
        {
            Format = VehicleDefinition.CurrentFormat,
            Name = "Example",
            Mass = 80_000,
            Length = 19,
            RotatingMassFactor = 1.1,
            Resistance = new(0, 0, 0),
            BrakeWeight = new(1, 1, 1),
            RunningGear = new(10, 3, 1),
            Drive = new() { MaxTractiveForce = 1, MaxPower = 1, MaxDynamicBrakeForce = 1, MaxDynamicBrakePower = 1, ForceRampRate = 1, MaxSpeed = 1 },
        };
        var train = new TrainSimulation([vehicle], line, line.Origin + 20);
        var registry = new VariableRegistry();
        TrainVariables.Register(registry, train);
        RouteVariables.Register(registry, line, train);
        new TrainService().Register(registry, () => line.StationNear(line.Destination));
        var rules = new SignalRules { Format = SignalRules.CurrentFormat, Name = "Example", SlowSpeedKmh = 40, DigitUnitKmh = 10, Types = [] };
        SignalVariables.Register(registry, new Interlocking(line, rules), train);
        CrossingVariables.Register(registry, new LevelCrossings(line), train);
        TimetableVariables.Register(registry, () => null);
        Register(registry, () => 0, () => false, () => 0);
        foreach (var protection in protections) protection(train).Register(registry);
        return registry;
    }
}
