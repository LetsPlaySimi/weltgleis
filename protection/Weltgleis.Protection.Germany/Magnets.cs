using Weltgleis.Core.Signalling;

namespace Weltgleis.Protection.Germany;

/// <summary>
/// Where track magnets lie and when they are switched on. The map does not know them, so they are placed by the rules for signals:
/// an estimate. See docs/train-protection.md.
/// </summary>
public sealed class Magnets(IReadOnlyList<Signal> signals)
{
    public const double Hz500Before = 260; // m in front of the signal, the usual distance today
    private const double SameMast = 50;    // m, a board this close to a distant signal belongs to it
    private const double Hz1000UpToKmh = 60; // an announced speed above this has no magnet
    private const double Hz500UpToKmh = 30;  // a main signal with a higher speed switches its 500 Hz magnet off

    /// <summary>The magnets that were on when the front of the train went from one place on the route to another.</summary>
    public IEnumerable<Magnet> Between(double from, double to)
    {
        if (to <= from) yield break;
        foreach (var signal in signals)
        {
            if (signal.RouteDistance is not { } at || at <= from || at - Hz500Before > to) continue;
            if (at <= to)
            {
                if (signal is { IsMain: true, State: Indication.Stop } && !IsOff(signal, "main", "combined")) yield return Magnet.Hz2000;
                else if (Announces(signal)) yield return Magnet.Hz1000;
            }
            if (at - Hz500Before > from && HasHz500(signal, at)) yield return Magnet.Hz500;
        }
    }

    /// <summary>Whether a signal tells the driver to slow down for the next one. Repeaters have no magnet.</summary>
    private bool Announces(Signal signal)
    {
        if (signal.Distant is not { } distant || Tag(signal, "distant:repeated") == "yes" || IsOff(signal, "distant", "combined")) return false;
        // A board (Ne 2) cannot show anything else, so its magnet is always on. Most boards only mark a distant signal, though.
        if (distant.Aspects is null)
            return !signals.Any(s => s.Distant?.Aspects is not null && Math.Abs((s.RouteDistance ?? double.NaN) - signal.RouteDistance!.Value) < SameMast);
        return signal.DistantAspect?.Name switch
        {
            "Vr0" or "Vr2" or "Ks2" => true,
            "Ks1 blinking" => signal.ShownDistantSpeed is null or <= Hz1000UpToKmh,
            _ => false,
        };
    }

    /// <summary>In front of signals that protect switches, not in front of block signals, and not if another signal stands in between.</summary>
    private bool HasHz500(Signal signal, double at) =>
        signal.IsMain && !IsOff(signal, "main", "combined")
        && (Tag(signal, "main:function") ?? Tag(signal, "combined:function")) is "entry" or "exit" or "intermediate"
        && (signal.State == Indication.Stop || signal.State == Indication.Slow && signal.SlowSpeedKmh <= Hz500UpToKmh)
        && !signals.Any(s => s.IsMain && s.RouteDistance > at - Hz500Before && s.RouteDistance < at);

    private static bool IsOff(Signal signal, params ReadOnlySpan<string> parts)
    {
        foreach (var part in parts)
            if (Tag(signal, part + ":deactivated") == "yes") return true;
        return false;
    }

    private static string? Tag(Signal signal, string key) => signal.Data.Tags.GetValueOrDefault(key);
}
