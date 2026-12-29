using Godot;
using Weltgleis.Core.Units;

namespace Weltgleis.Game;

/// <summary>Placeholder scene that proves the game can use the engine-independent core.</summary>
public partial class Main : Node3D
{
    public override void _Ready() =>
        GD.Print($"Weltgleis started. 10 m/s = {SpeedConversion.ToKilometresPerHour(10)} km/h");
}
