using Weltgleis.Core.Simulation;
using Weltgleis.Core.Units;
using Weltgleis.Core.Variables;

namespace Weltgleis.Core.Network;

/// <summary>Publishes the route under a train in the variable registry.</summary>
public static class RouteVariables
{
    public static void Register(VariableRegistry registry, RouteLine line, TrainSimulation train)
    {
        void Read(string name, string unit, Func<double> read) =>
            registry.Add(new Variable(name, VariableKind.Number, unit, read));

        // Writing a graph point sets the destination there, if it can be reached without reversing.
        registry.Add(new Variable("route.destination.point", VariableKind.Integer, "", () => line.DestinationPoint,
            v => line.TrySetDestination((int)v, train.Position), 0, line.Graph.Count - 1));
        // The train stops centred on the destination.
        Read("track.stop.distance", "m", () => line.Destination + train.Length / 2 - train.Position);
        Read("track.gradient_permille", "permille", () => line.GradientAt(train.Position) * 1000);
        Read("track.speed_limit_kmh", "km/h",
            () => SpeedConversion.ToKilometresPerHour(line.SpeedLimitAt(train.Position)));
    }
}
