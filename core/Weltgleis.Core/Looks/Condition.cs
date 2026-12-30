namespace Weltgleis.Core.Looks;

/// <summary>How worn a thing is. All numbers go from 0 to 1.</summary>
/// <param name="Seed">Where in the noise it lies, so that no two things have the same spots.</param>
/// <param name="Dirt">Grime, brake dust and moss.</param>
/// <param name="Decay">Rust, chipped paint, cracks and repairs.</param>
/// <param name="Shade">Makes the colour a little lighter or darker than that of its neighbours.</param>
public readonly record struct Condition(double Seed, double Dirt, double Decay, double Shade)
{
    // The numbers in this file are estimates that only matter for the looks.
    private const int SeedPurpose = 1, DirtPurpose = 2, DecayPurpose = 3, ShadePurpose = 4;
    private const double LineSize = 1500; // m over which the state of the line changes between stations

    /// <summary>
    /// The state of one thing. Most are as worn as their surroundings, and a few are much worse.
    /// </summary>
    public static Condition Of(Variation thing, Surroundings surroundings) => new(
        thing.Value(SeedPurpose),
        Worn(thing.Value(DirtPurpose), surroundings.Dirt),
        Worn(thing.Value(DecayPurpose), surroundings.Decay),
        thing.Value(ShadePurpose));

    private static double Worn(double chance, double typical) =>
        Math.Clamp(typical + 0.3 * (chance - 0.5) + 0.45 * Math.Pow(chance, 12), 0, 1);

    /// <summary>What a stretch of line is like away from the stations. Degrees.</summary>
    public static Surroundings AlongLine(double latitude, double longitude) => new(
        0.25 + 0.3 * Variation.Field(latitude, longitude, LineSize, 11),
        0.15 + 0.35 * Variation.Field(latitude, longitude, LineSize, 12));
}

/// <summary>How dirty and how worn most things in a place are, from 0 to 1.</summary>
public readonly record struct Surroundings(double Dirt, double Decay);

public enum Upkeep { Tidy, Normal, RunDown }

/// <summary>What makes a station different from the next one.</summary>
/// <param name="Paving">Which of the pavings of the country it has.</param>
/// <param name="PavingColour">From 0 to 1, which of the colours of the paving.</param>
/// <param name="Marking">From 0 to 1, for the markings that only some stations have.</param>
public sealed record StationCharacter(Upkeep Upkeep, Surroundings Surroundings, int Paving, double PavingColour, double Marking)
{
    // Estimates: more than half of the stations are neither new nor neglected.
    private const double Tidy = 0.25, Normal = 0.55, RunDown = 0.2;

    /// <param name="pavings">How common each paving is.</param>
    public static StationCharacter Of(Variation station, ReadOnlySpan<double> pavings)
    {
        var upkeep = (Upkeep)station.Pick(21, Tidy, Normal, RunDown);
        var (dirt, decay) = upkeep switch { Upkeep.Tidy => (0.12, 0.05), Upkeep.Normal => (0.35, 0.28), _ => (0.62, 0.6) };
        return new(upkeep, new(dirt + 0.14 * station.Value(22), decay + 0.14 * station.Value(23)), station.Pick(24, pavings), station.Value(25), station.Value(26));
    }
}
