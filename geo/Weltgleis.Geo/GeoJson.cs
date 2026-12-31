using System.Text.Json.Serialization;
using Weltgleis.Core.Network;
using Weltgleis.Core.Simulation;
using Weltgleis.Geo.Packs;
using Weltgleis.Geo.Trains;

namespace Weltgleis.Geo;

/// <summary>The files of this library, see <see cref="Core.CoreJson"/>.</summary>
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(PackInfo))]
[JsonSerializable(typeof(PackChanges))]
[JsonSerializable(typeof(PackIndex))]
[JsonSerializable(typeof(PackSettings))]
[JsonSerializable(typeof(PlannedVehicle[]))]
[JsonSerializable(typeof(RailNetwork))]
[JsonSerializable(typeof(RouteInfo))]
[JsonSerializable(typeof(SectionInfo))]
[JsonSerializable(typeof(ServiceAddresses))]
[JsonSerializable(typeof(TrainIndex))]
[JsonSerializable(typeof(TrainIndex.Raw))]
[JsonSerializable(typeof(TrainService))]
[JsonSerializable(typeof(VehicleInfo))]
[JsonSerializable(typeof(LiveryInfo))]
internal sealed partial class GeoJson : JsonSerializerContext;
