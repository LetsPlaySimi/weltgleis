using Weltgleis.Core.Simulation;
using Weltgleis.Core.Variables;

namespace Weltgleis.Core.Track;

/// <summary>Publishes the line under a train in the variable registry.</summary>
public static class TrackVariables
{
    public static void Register(VariableRegistry registry, TrackLayout track, TrainSimulation train)
    {
        registry.Add(new Variable("track.switch.diverging", VariableKind.Switch, "", () => track.SwitchDiverging ? 1 : 0,
            v => track.TrySetSwitch(v != 0, train.Position), 0, 1, () => track.CanSwitch(train.Position)));
        registry.Add(new Variable("track.switch.distance", VariableKind.Number, "m",
            () => track.SwitchPosition - train.Position));
        registry.Add(new Variable("track.gradient_permille", VariableKind.Number, "permille",
            () => track.GradientAt(train.Position) * 1000));
    }
}
