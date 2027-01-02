namespace Weltgleis.Core.Braking;

/// <summary>
/// The compressed air of a train: the main reservoirs of all powered vehicles, joined by a pipe, and the switch that starts their
/// compressors. Pressures are in bar (gauge), amounts of air in litres at the pressure of the atmosphere. Nothing leaks.
/// Sources and estimates are in docs/physics.md.
/// </summary>
public sealed class AirSupply(int compressors)
{
    public const double SwitchOnPressure = 8.5, SwitchOffPressure = 10;
    public const double ReservoirVolume = 800;  // l for each powered vehicle
    public const double Delivery = 2400 / 60.0; // l/s of one compressor (estimate)
    public const double PipeVolume = 0.8;       // l for each metre of brake pipe: 32 mm inside
    public const double CylinderAir = 25;       // l for each vehicle and full brake application
    public const double DoorAir = 20;           // l for each movement of the doors on one side of a vehicle (estimate)
    public const double LowHornAir = 1042.3 / 60, HighHornAir = 278 / 60.0; // l/s
    /// <summary>Horns are made for 5 to 10 bar.</summary>
    public const double HornPressure = 5;

    private const double StartPressure = 9; // somewhere between the two, as in a train that has just been used

    private readonly double _volume = ReservoirVolume * Math.Max(1, compressors);

    public double Pressure { get; private set; } = StartPressure;
    /// <summary>Whether the compressors should run: from the lower pressure until the upper one is reached.</summary>
    public bool NeedsAir { get; private set; }

    internal void Add(double litres)
    {
        Pressure = Math.Max(0, Pressure + litres / _volume);
        NeedsAir = Pressure < SwitchOnPressure || NeedsAir && Pressure < SwitchOffPressure;
    }

    internal void Use(double litres) => Add(-litres);
}
