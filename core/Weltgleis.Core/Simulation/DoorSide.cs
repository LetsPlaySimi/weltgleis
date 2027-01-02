using Weltgleis.Core.Vehicles;

namespace Weltgleis.Core.Simulation;

/// <summary>The doors on one side of a vehicle, which all move together.</summary>
/// <param name="patience">Seconds until somebody presses the button at a released door.</param>
public sealed class DoorSide(Doors doors, double patience)
{
    private double _released;

    /// <summary>From 0, closed and locked, to 1, open.</summary>
    public double Position { get; private set; }
    /// <summary>1 while they open, -1 while they close.</summary>
    public int Motion { get; private set; }

    /// <param name="open">Whether the driver opens them, without waiting for a passenger.</param>
    internal void Step(bool released, bool open, double step)
    {
        _released = released ? _released + step : 0;
        var opens = released && (open || Position > 0 || _released >= patience);
        var before = Position;
        Position = opens ? Math.Min(1, before + step / doors.OpenTime) : Math.Max(0, before - step / doors.CloseTime);
        Motion = Math.Sign(Position - before);
    }
}
