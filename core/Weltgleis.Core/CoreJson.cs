using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Weltgleis.Core.Cabin;
using Weltgleis.Core.Interface;
using Weltgleis.Core.Looks;
using Weltgleis.Core.Network;
using Weltgleis.Core.Signalling;
using Weltgleis.Core.Sound;
using Weltgleis.Core.Vehicles;

namespace Weltgleis.Core;

/// <summary>
/// How the files of the core are read and written. The code for it is made when the game is compiled, because on iOS there is no
/// compiler at run time that could do it then. Every kind of file needs a line here, and its options need <see cref="Named{T}"/>
/// for each enum in it.
/// </summary>
[JsonSerializable(typeof(CabDefinition))]
[JsonSerializable(typeof(GraphicsSettings))]
[JsonSerializable(typeof(InterfaceSettings))]
[JsonSerializable(typeof(LookStyle))]
[JsonSerializable(typeof(NetworkData))]
[JsonSerializable(typeof(NetworkOverrides))]
[JsonSerializable(typeof(SoundDefinition))]
[JsonSerializable(typeof(SoundSettings))]
[JsonSerializable(typeof(StationStyle))]
[JsonSerializable(typeof(SignalRules))]
[JsonSerializable(typeof(VehicleDefinition))]
public sealed partial class CoreJson : JsonSerializerContext
{
    /// <summary>Writes an enum as its name, such as "bothEnds".</summary>
    public static JsonConverter Named<T>(bool allowNumbers = false) where T : struct, Enum =>
        new JsonStringEnumConverter<T>(JsonNamingPolicy.CamelCase, allowNumbers);
}

public static class JsonOptions
{
    /// <summary>How to read and write a type with these options.</summary>
    public static JsonTypeInfo<T> Of<T>(this JsonSerializerOptions options) => (JsonTypeInfo<T>)options.GetTypeInfo(typeof(T));
}
