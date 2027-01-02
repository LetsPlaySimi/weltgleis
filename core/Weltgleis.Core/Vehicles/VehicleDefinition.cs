using System.Text.Json;
using System.Text.Json.Serialization;

namespace Weltgleis.Core.Vehicles;

/// <summary>Running resistance F = A + B v + C v², with v in m/s and F in newtons.</summary>
public sealed record RunningResistance(double A, double B, double C);

/// <summary>Electric drive and electric (dynamic) brake of a powered vehicle.</summary>
public sealed record Drive
{
    /// <summary>False if the vehicle makes its own power, for example with a diesel engine.</summary>
    public bool NeedsCatenary { get; init; } = true;
    public required double MaxTractiveForce { get; init; }      // N
    public required double MaxPower { get; init; }              // W at the wheel
    public required double MaxDynamicBrakeForce { get; init; }  // N
    public required double MaxDynamicBrakePower { get; init; }  // W
    public required double ForceRampRate { get; init; }         // N/s
    public required double MaxSpeed { get; init; }              // m/s, traction is cut above this
}

/// <summary>Braked weight per brake position, in kilograms, as painted on real vehicles.</summary>
public sealed record BrakeWeights(double G, double P, double R);

/// <summary>Two bogies with two axles each. Lengths in metres.</summary>
public sealed record RunningGear(double BogieSpacing, double AxleSpacing, double WheelDiameter);

/// <summary>How long the passenger doors of a vehicle take, in seconds.</summary>
public sealed record Doors(double OpenTime, double CloseTime)
{
    /// <summary>An electric sliding plug door of a metro: 2.5 and 3 s, each ± 0.5 s. For other vehicles this is an estimate (docs/physics.md).</summary>
    public static Doors Usual { get; } = new(2.5, 3);
}

/// <summary>The ends of a vehicle that it can be driven from.</summary>
public enum Cabs { None, Front, Both }

/// <summary>Everything the simulation knows about a vehicle. Loaded from JSON, all values in SI units.</summary>
public sealed record VehicleDefinition
{
    public const int CurrentFormat = 1;

    public required int Format { get; init; }
    public required string Name { get; init; }
    public required double Mass { get; init; }               // kg
    public required double Length { get; init; }             // m over buffers
    public required double RotatingMassFactor { get; init; }
    public required RunningResistance Resistance { get; init; }
    public required BrakeWeights BrakeWeight { get; init; }
    public double ParkingBrakeForce { get; init; }           // N
    public bool HasWheelSlideProtection { get; init; }
    public bool HasWheelSlipProtection { get; init; }
    /// <summary>How well the vehicle uses the adhesion of Curtius and Kniffler (1 = exactly that).</summary>
    public double AdhesionUtilisation { get; init; } = 1;
    public Drive? Drive { get; init; }
    public required RunningGear RunningGear { get; init; }
    public Cabs Cabs { get; init; }
    /// <summary>What the vehicle is allowed to run in m/s. Can be left out for vehicles with a drive, which has its own.</summary>
    public double? MaxSpeed { get; init; }
    /// <summary>The doors for passengers, if it has any.</summary>
    public Doors? Doors { get; init; }

    [JsonIgnore]
    public double? TopSpeed => MaxSpeed ?? Drive?.MaxSpeed;

    private static readonly JsonSerializerOptions Options = new()
    {
        TypeInfoResolver = CoreJson.Default,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { CoreJson.Named<Cabs>() },
    };

    public static VehicleDefinition FromJson(string json)
    {
        var vehicle = JsonSerializer.Deserialize(json, Options.Of<VehicleDefinition>())
            ?? throw new JsonException("The vehicle file is empty.");
        if (vehicle.Format != CurrentFormat)
            throw new JsonException($"{vehicle.Name}: unsupported vehicle format {vehicle.Format}.");
        if (vehicle.Mass <= 0 || vehicle.Length <= 0 || vehicle.RotatingMassFactor < 1)
            throw new JsonException($"{vehicle.Name}: mass and length must be positive, rotatingMassFactor at least 1.");
        if (vehicle.RunningGear.BogieSpacing <= 0 || vehicle.RunningGear.AxleSpacing <= 0 || vehicle.RunningGear.WheelDiameter <= 0
            || vehicle.RunningGear.BogieSpacing >= vehicle.Length)
            throw new JsonException($"{vehicle.Name}: the running gear does not fit the vehicle.");
        if (vehicle.MaxSpeed <= 0 || vehicle.Drive is { MaxSpeed: <= 0 } or { MaxPower: <= 0 } or { MaxTractiveForce: <= 0 })
            throw new JsonException($"{vehicle.Name}: speed, power and tractive force must be positive.");
        if (vehicle.Doors is { OpenTime: <= 0 } or { CloseTime: <= 0 })
            throw new JsonException($"{vehicle.Name}: doors take some time.");
        return vehicle;
    }
}
