namespace Weltgleis.Core.Vehicles;

/// <summary>A vehicle as it stands in a train.</summary>
/// <param name="Turned">Whether its rear end is in front.</param>
public sealed record CoupledVehicle(VehicleDefinition Definition, bool Turned = false)
{
    /// <summary>Whether somebody can drive from the end that is in front.</summary>
    public bool HasLeadingCab => Definition.Cabs == Cabs.Both || Definition.Cabs == Cabs.Front && !Turned;
}

/// <summary>What keeps a train from leaving.</summary>
public enum ConsistProblem { Empty, TooManyVehicles, NoCabInFront, NoDrive }

/// <summary>What can be said about a train before it runs. The first vehicle leads.</summary>
public sealed record Consist(IReadOnlyList<CoupledVehicle> Vehicles)
{
    /// <summary>More than any passenger train has, and few enough to draw.</summary>
    public const int MostVehicles = 40;

    public double Length => Vehicles.Sum(v => v.Definition.Length); // m
    public double Mass => Vehicles.Sum(v => v.Definition.Mass);     // kg
    public double Power => Vehicles.Sum(v => v.Definition.Drive?.MaxPower ?? 0); // W

    /// <summary>What the slowest vehicle allows in m/s, or null if no vehicle has a limit.</summary>
    public double? MaxSpeed => Vehicles.Min(v => v.Definition.TopSpeed);

    /// <summary>Whether every vehicle with a drive needs an overhead line.</summary>
    public bool NeedsCatenary => Vehicles.Any(v => v.Definition.Drive is not null)
        && Vehicles.All(v => v.Definition.Drive is null or { NeedsCatenary: true });

    /// <summary>The first thing that is wrong, or null if the train can run.</summary>
    public ConsistProblem? Problem =>
        Vehicles.Count == 0 ? ConsistProblem.Empty
        : Vehicles.Count > MostVehicles ? ConsistProblem.TooManyVehicles
        : Vehicles.All(v => v.Definition.Drive is null) ? ConsistProblem.NoDrive
        : !Vehicles[0].HasLeadingCab ? ConsistProblem.NoCabInFront
        : null;
}
