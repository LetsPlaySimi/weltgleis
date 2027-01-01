namespace Weltgleis.Core.Looks;

/// <summary>
/// What comes out of the exhaust of one diesel vehicle, for the looks only. A modern engine with common rail injection shows no smoke in any steady
/// state, see https://mart.cummins.com/imagelibrary/data/assetfiles/0032425.pdf. What remains is one puff of soot while it starts, a hint of it when the
/// power rises faster than the turbochargers bring air, and hot air. All numbers are estimates.
/// </summary>
public sealed class EngineExhaust
{
    private const double PuffRise = 0.15, PuffEnd = 1.1; // s after the start. What has come out is gone about two seconds later
    private const double TurboLag = 1.5;                 // s in which the air follows the fuel
    private const double LagFrom = 0.3, LagFull = 1, MostHint = 0.12; // load without air, and the soot at the most
    private const double IdleHeat = 0.3;                 // share of the hot air at full power
    private const double WarmsIn = 6;                    // s in which the exhaust follows the load

    private double? _sinceStart; // s, null while it does not run
    private bool _known;
    private double _air;

    /// <summary>Soot that leaves it now, from 0 to 1. Nearly always 0.</summary>
    public double Soot { get; private set; }
    /// <summary>How much hot air is above it, from 0 to 1.</summary>
    public double Heat { get; private set; }

    /// <param name="running">Whether the engine runs.</param>
    /// <param name="load">Share of its greatest power, see <see cref="TrainEffects.LoadOf"/>.</param>
    public void Advance(double seconds, bool running, double load)
    {
        load = running ? Math.Clamp(load, 0, 1) : 0;
        var heat = running ? IdleHeat + (1 - IdleHeat) * load : 0;
        if (!_known)
        {
            // One that runs already when it is first seen was started long ago.
            (_known, _sinceStart, _air, Heat) = (true, running ? PuffEnd : null, load, heat);
            return;
        }
        _sinceStart = running ? (_sinceStart ?? 0) + seconds : null;
        _air += (load - _air) * (1 - Math.Exp(-seconds / TurboLag));
        Heat += (heat - Heat) * (1 - Math.Exp(-seconds / WarmsIn));
        var hint = MostHint * Math.Clamp((load - _air - LagFrom) / (LagFull - LagFrom), 0, 1);
        var puff = _sinceStart is { } t && t < PuffEnd ? Math.Min(t / PuffRise, 1) * (1 - t / PuffEnd) : 0;
        Soot = Math.Max(puff, hint);
    }
}
