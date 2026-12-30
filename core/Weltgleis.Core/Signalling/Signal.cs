using System.Globalization;
using Weltgleis.Core.Network;

namespace Weltgleis.Core.Signalling;

/// <summary>A signal in the world: where it stands, what it is made of and what it shows now.</summary>
public sealed class Signal
{
    internal Signal(SignalData data, SignalRules rules, Point at, double height, Point forward, double offset)
    {
        (Data, At, Height, Forward, Offset) = (data, at, height, forward, offset);
        string? Tag(string key) => data.Tags.GetValueOrDefault(key);
        SignalType? Type(string key) => Tag(key) is { } value ? rules.Types.GetValueOrDefault(value) : null;

        Combined = Type("combined");
        Main = Combined ?? Type("main");
        Distant = Combined ?? Type("distant");
        Shunting = Type("minor");
        States = Tag(Combined is null ? "main:states" : "combined:states");
        // Some mappers enter a shunting signal as a main signal.
        if (Main is { Shunting: true }) (Main, Shunting) = (null, Main);
        else if (Main is null) States = Tag("minor:states");
        Speed = Type("speed_limit");
        SpeedDistant = Type("speed_limit_distant");
        Speeds = Numbers(Tag("speed_limit:speed"));
        SpeedsDistant = Numbers(Tag("speed_limit_distant:speed"));
    }

    public SignalData Data { get; }
    /// <summary>The place on the smoothed track, the height of the rail there and the direction of travel.</summary>
    public Point At { get; }
    public double Height { get; }
    public Point Forward { get; }
    /// <summary>Where the mast stands: metres to the right of the track, negative to the left.</summary>
    public double Offset { get; }
    /// <summary>The foot of the mast.</summary>
    public Point Mast => At + new Point(-Forward.Z, Forward.X) * Offset;
    /// <summary>Whether it hangs above the track instead, from a gantry.</summary>
    public bool Overhead => Data.Tags.GetValueOrDefault("position") is "bridge" or "overhead";

    /// <summary>Whether it stands between the rails of its own track.</summary>
    public bool IsInTrack => Data.Tags.GetValueOrDefault("position") == "in_track";
    /// <summary>Whether it is a small one close to the ground.</summary>
    public bool IsLow => Main is null && Data.Tags.GetValueOrDefault("minor:height") == "dwarf"
        || Data.Tags.GetValueOrDefault("main:height") == "dwarf";

    public SignalType? Main { get; }
    public SignalType? Distant { get; }
    public SignalType? Combined { get; }
    public SignalType? Shunting { get; }
    public SignalType? Speed { get; }
    public SignalType? SpeedDistant { get; }
    /// <summary>The states the map lists for the main or shunting signal, or null.</summary>
    internal string? States { get; }
    /// <summary>The speed belongs to what the main signal says, instead of standing for itself.</summary>
    internal bool HasOwnSpeed => IsMain && Speed is { WithSignal: true };
    /// <summary>The speed is a painted sign, so it applies whenever the signal clears.</summary>
    internal bool HasFixedSpeed => HasOwnSpeed && Speeds.Count > 0 && !HasSpeedLight;
    internal bool HasSpeedLight => Data.Tags.GetValueOrDefault("speed_limit:form") == "light";
    /// <summary>Speeds in km/h the signal or board can show.</summary>
    public IReadOnlyList<double> Speeds { get; }
    public IReadOnlyList<double> SpeedsDistant { get; }

    /// <summary>Whether this signal ends a block and can stop a train.</summary>
    public bool IsMain => Main is not null;

    /// <summary>Distance along the route, or null if the signal does not apply to the route.</summary>
    public double? RouteDistance { get; internal set; }

    /// <summary>What a main or shunting signal says; null for others. A shunting signal knows no "slow".</summary>
    public Indication? State { get; internal set; }
    /// <summary>Speed in km/h that goes with a slow indication, otherwise 0.</summary>
    public double SlowSpeedKmh { get; internal set; }
    public AspectRule? MainAspect { get; internal set; }
    /// <summary>The distant part of a signal head; null while it is dark.</summary>
    public AspectRule? DistantAspect { get; internal set; }
    /// <summary>Speeds in km/h shown by the signal for itself and as an announcement, null while dark.</summary>
    public double? ShownSpeed { get; internal set; }
    public double? ShownDistantSpeed { get; internal set; }

    public string AspectName =>
        MainAspect is { } main && DistantAspect is { } distant && !ReferenceEquals(main, distant)
            ? $"{main.Name} / {distant.Name}"
            : MainAspect?.Name ?? DistantAspect?.Name ?? "";

    /// <summary>Reads speeds such as "60" or "70;?" and skips what is not a number.</summary>
    private static double[] Numbers(string? text) => (text ?? "").Split(';')
        .Select(part => double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0)
        .Where(v => v > 0)
        .ToArray();
}
