using Weltgleis.Core.Network;
using Weltgleis.Core.Simulation;
using Weltgleis.Core.Variables;

namespace Weltgleis.Core.Signalling;

/// <summary>Publishes the signals in the variable registry. States: 0 stop, 1 proceed slowly, 2 proceed.</summary>
public static class SignalVariables
{
    public static void Register(VariableRegistry registry, Interlocking interlocking, TrainSimulation train)
    {
        void Read(string name, VariableKind kind, string unit, Func<double> read) =>
            registry.Add(new Variable(name, kind, unit, read));

        Signal? Next() => interlocking.NextMain(train.Position);
        // Without a signal ahead the distance and the state are -1.
        Read("track.signal.next.distance", VariableKind.Number, "m",
            () => Next() is { } s ? s.RouteDistance!.Value - train.Position : -1);
        Read("track.signal.next.state", VariableKind.Integer, "", () => Next()?.State is { } state ? (int)state : -1);
        Read("track.signal.next.speed_kmh", VariableKind.Number, "km/h", () => Next()?.SlowSpeedKmh ?? 0);
        Read("track.signal.passed_at_stop", VariableKind.Integer, "", () => interlocking.PassedAtStop);

        foreach (var signal in interlocking.Signals.Where(s => s.IsMain))
        {
            var id = signal.Data.Id;
            Read($"world.signal.{id}.state", VariableKind.Integer, "", () => (int)(signal.State ?? Indication.Stop));
            registry.Add(new Variable($"world.signal.{id}.hold", VariableKind.Switch, "",
                () => interlocking.IsHeld(id) ? 1 : 0, v => interlocking.Hold(id, v != 0), 0, 1));
        }
    }
}
