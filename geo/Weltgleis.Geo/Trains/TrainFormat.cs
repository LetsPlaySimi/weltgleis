using System.Text.Json.Serialization;
using Weltgleis.Core.Vehicles;
using Weltgleis.Geo.Packs;

namespace Weltgleis.Geo.Trains;

/// <summary>What a vehicle is used for. A driving trailer is a coach with a cab.</summary>
public enum VehicleKind { Locomotive, Coach, Wagon }

/// <summary>A horizontal band on the sides of a vehicle. Heights are in metres above the rails.</summary>
public sealed record PaintBand(double From, double To, string Colour);

/// <summary>
/// A stand-in for vehicles without a model: the game draws a box in these colours (#rrggbb). Later bands cover earlier ones.
/// </summary>
public sealed record Paint
{
    public required string Body { get; init; }
    public required string Roof { get; init; }
    public string Underframe { get; init; } = "#2b2d30";
    public PaintBand[] Bands { get; init; } = [];
    /// <summary>What is written on the sides.</summary>
    public string Text { get; init; } = "";
    public string TextColour { get; init; } = "#ffffff";
}

/// <summary>What a vehicle is and who described it: the file vehicle.json. See docs/train-format.md.</summary>
public sealed record VehicleInfo
{
    public const int CurrentFormat = 1;
    public const string FileName = "vehicle.json", PhysicsName = "physics.json", Liveries = "liveries";

    public required int Format { get; init; }
    /// <summary>The name of the folder.</summary>
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string Description { get; init; } = "";
    public required VehicleKind Kind { get; init; }
    public required string[] Authors { get; init; }
    /// <summary>SPDX name.</summary>
    public required string License { get; init; }
    /// <summary>Where the model is from, if somebody else made it.</summary>
    public string? Source { get; init; }

    public static VehicleInfo FromJson(string json, bool strict = false) => PackJson.Read<VehicleInfo>(json, strict);
}

/// <summary>How a vehicle is painted: the file livery.json.</summary>
public sealed record LiveryInfo
{
    public const string FileName = "livery.json";

    public required int Format { get; init; }
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string[] Authors { get; init; }
    public required string License { get; init; }
    /// <summary>Where the textures are from, if somebody else made them.</summary>
    public string? Source { get; init; }
    /// <summary>Only for vehicles without a model.</summary>
    public Paint? Paint { get; init; }
    /// <summary>The language of the screens in the cab, such as "de". It has to be one of those in cab.json. English if left out.</summary>
    public string? Language { get; init; }

    public static LiveryInfo FromJson(string json, bool strict = false) => PackJson.Read<LiveryInfo>(json, strict);
}

/// <summary>What is needed to draw a vehicle from the side before it is downloaded.</summary>
public sealed record VehicleShape(double Length, RunningGear RunningGear, Cabs Cabs, bool Pantograph)
{
    public static VehicleShape Of(VehicleDefinition vehicle) =>
        new(vehicle.Length, vehicle.RunningGear, vehicle.Cabs, vehicle.Drive is { NeedsCatenary: true });

    [JsonIgnore]
    public bool IsPossible => Length is >= 5 and <= 60 && RunningGear is { WheelDiameter: >= 0.3 and <= 2.5, AxleSpacing: >= 1 and <= 6 } gear
        && gear.BogieSpacing > gear.AxleSpacing && gear.BogieSpacing + gear.AxleSpacing < Length;
}

/// <summary>A vehicle of a train that the player has put together.</summary>
public sealed record PlannedVehicle(string Vehicle, string Livery, bool Turned = false);
