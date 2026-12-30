using Weltgleis.Core.Looks;
using Weltgleis.Core.Vehicles;
using Weltgleis.Geo.Trains;

namespace Weltgleis.Game.Trains;

/// <summary>A vehicle in one of its liveries, as it stands in a train or can be put into one.</summary>
public sealed record Carriage(StockVehicle Vehicle, StockLivery Livery, bool Turned = false)
{
    public VehicleDefinition Definition => Vehicle.Definition;
    public CoupledVehicle Coupled => new(Definition, Turned);
    public PlannedVehicle Planned => new(Vehicle.Info.Id, Livery.Info.Id, Turned);
    /// <summary>How dirty and worn it usually is.</summary>
    public WearRange Wear => Livery.Info.Wear ?? Vehicle.Info.UsualWear;
    public string Name => $"{Vehicle.Info.Name}, {Livery.Info.Name}";
}
