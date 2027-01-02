namespace Weltgleis.Core.Braking;

/// <summary>
/// The brake pipe along the train. The pressure set at the driver's valve travels backwards with a finite
/// speed, so each vehicle sees the front pressure with a delay. Pressures are in bar (gauge).
/// </summary>
public sealed class BrakePipe
{
    public const double RunningPressure = 5.0;
    public const double FirstApplication = 0.4;
    public const double FullServiceReduction = 1.5;
    public const double PropagationSpeed = 250; // m/s, estimate

    private const double ServiceVentRate = 1.0, EmergencyVentRate = 10.0, RunningFillRate = 0.5, ReleaseFillRate = 1.5;

    private readonly double[] _history;
    private readonly double _step;
    private readonly double _fillSlowdown;
    private int _newest;

    public BrakePipe(double trainLength, double step)
    {
        _step = step;
        // A long pipe takes longer to refill. Estimate.
        _fillSlowdown = 1 + trainLength / 200;
        _history = new double[(int)Math.Ceiling(trainLength / PropagationSpeed / step) + 2];
        Array.Fill(_history, RunningPressure);
    }

    public double FrontPressure => _history[_newest];

    /// <param name="supply">Pressure of the air that fills the pipe.</param>
    /// <returns>How much the pressure at the front rose.</returns>
    public double Step(BrakeValvePosition position, double service, double supply = double.PositiveInfinity)
    {
        var current = FrontPressure;
        var next = position switch
        {
            BrakeValvePosition.Release => Toward(current, RunningPressure, ReleaseFillRate / _fillSlowdown),
            BrakeValvePosition.Running => Toward(current, RunningPressure, RunningFillRate / _fillSlowdown),
            // Service braking only ever lowers the pressure to the selected value, or raises it again.
            BrakeValvePosition.Service => Toward(current, ServiceTarget(service),
                ServiceTarget(service) < current ? ServiceVentRate : RunningFillRate / _fillSlowdown),
            BrakeValvePosition.Emergency => Toward(current, 0, EmergencyVentRate),
            _ => current,
        };
        next = Math.Min(next, Math.Max(current, supply));
        _newest = (_newest + 1) % _history.Length;
        _history[_newest] = next;
        return Math.Max(0, next - current);
    }

    /// <summary>Pressure at a distance behind the driver's valve.</summary>
    public double PressureAt(double distance)
    {
        var delay = Math.Min((int)Math.Round(distance / PropagationSpeed / _step), _history.Length - 1);
        return _history[(_newest - delay + _history.Length) % _history.Length];
    }

    public static double ServiceTarget(double service) => service <= 0
        ? RunningPressure
        : RunningPressure - FirstApplication - Math.Min(service, 1) * (FullServiceReduction - FirstApplication);

    private double Toward(double from, double to, double rate) =>
        from < to ? Math.Min(to, from + rate * _step) : Math.Max(to, from - rate * _step);
}
