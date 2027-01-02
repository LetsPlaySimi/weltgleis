using Weltgleis.Core.Simulation;
using Weltgleis.Core.Units;
using Weltgleis.Core.Variables;

namespace Weltgleis.Core.Network;

/// <summary>Publishes the route under a train in the variable registry.</summary>
public static class RouteVariables
{
    /// <param name="stop">The next stop of a timetable and where the front of the train stops there, or null for the destination.</param>
    public static void Register(VariableRegistry registry, RouteLine line, TrainSimulation train, Func<(string Name, double Place)?>? stop = null)
    {
        // The train stops centred on the destination.
        (string Name, double Place) Stop() => stop?.Invoke() ?? (line.StationNear(line.Destination), line.Destination + train.Length / 2);

        void Read(string name, string unit, Func<double> read) =>
            registry.Add(new Variable(name, VariableKind.Number, unit, read));

        // Writing a graph point sets the destination there, if it can be reached without reversing.
        registry.Add(new Variable("route.destination.point", VariableKind.Integer, "", () => line.DestinationPoint,
            v => line.TrySetDestination((int)v, train.Position), 0, line.Graph.Count - 1));
        Read("track.stop.distance", "m", () => Stop().Place - train.Position);
        registry.Add(new Variable("track.stop.name", () => Stop().Name));
        // The next station on the way, whether the train stops there or not. Without one the distance is -1.
        registry.Add(new Variable("track.station.next.name", () => line.NextStation(train.Position)?.Name ?? ""));
        Read("track.station.next.distance", "m", () => line.NextStation(train.Position) is { } next ? next.Distance - train.Position : -1);
        Read("track.gradient_permille", "permille", () => line.GradientAt(train.Position) * 1000);
        Read("track.speed_limit_kmh", "km/h",
            () => SpeedConversion.ToKilometresPerHour(line.SpeedLimitAt(train.Position)));
    }
}
