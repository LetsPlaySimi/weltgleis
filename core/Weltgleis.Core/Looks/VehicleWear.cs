namespace Weltgleis.Core.Looks;

/// <summary>How dirty and worn something may be: 0 is new and washed, 1 has not seen a workshop for years.</summary>
public sealed record WearRange(double From, double To)
{
    public bool IsPossible => From >= 0 && From <= To && To <= 1;
}

/// <summary>
/// How worn one vehicle is while it is in the world. It is thrown when the vehicle appears and stays until it is gone, so that no two
/// are the same. All numbers go from 0 to 1.
/// </summary>
/// <param name="Seed">Where in the noise it lies: where the spots, the scratches and the grease are.</param>
/// <param name="Sides">Dust and streaks on the body.</param>
/// <param name="Frame">Brake dust and oil on the frame, the bogies and the wheels.</param>
/// <param name="Roof">Soot and what falls from the contact wire.</param>
/// <param name="Ends">Insects, and what the vehicle in front has thrown up.</param>
/// <param name="Glass">Dust on the windows.</param>
/// <param name="Scratches">On paint, glass and panels.</param>
/// <param name="Floor">What shoes have carried in.</param>
/// <param name="Buffers">Grease and scratches on the faces of the buffers.</param>
/// <param name="Age">How much the body has been through. An old locomotive can be freshly washed.</param>
public readonly record struct VehicleWear(
    double Seed, double Sides, double Frame, double Roof, double Ends, double Glass, double Scratches, double Floor, double Buffers, double Age)
{
    // The numbers in this file are estimates that only matter for the looks.
    private const double Spread = 0.4; // how much the single parts of a vehicle differ from each other, as a share

    /// <summary>Throws the state of a vehicle. Its parts differ, but each of them stays in the range.</summary>
    /// <param name="age">How old the body looks, if that is not the same as how dirty it is.</param>
    public static VehicleWear Throw(WearRange range, Random random, WearRange? age = null)
    {
        var typical = range.From + (range.To - range.From) * random.NextDouble();
        double Part() => Math.Clamp(typical * (1 + Spread * (2 * random.NextDouble() - 1)), range.From, range.To);
        return new(random.NextDouble(), Part(), Part(), Part(), Part(), Part(), Part(), Part(), Part(),
            age is null ? typical : age.From + (age.To - age.From) * random.NextDouble());
    }
}
