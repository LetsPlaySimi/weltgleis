namespace Weltgleis.Core.Looks;

/// <summary>What the sides of a vehicle are made of, which decides how even they stay.</summary>
public enum BodyShell
{
    /// <summary>Flat sheets of steel, welded onto posts.</summary>
    Steel,
    /// <summary>Steel with long grooves, which make it stiff.</summary>
    Ribbed,
    /// <summary>Long hollow profiles of aluminium.</summary>
    Aluminium,
}

/// <summary>
/// How uneven the sides of a vehicle are. Welding bends thin sheets between the posts, and over the years something pushes against them here
/// and there. It is only millimetres, and only seen because reflections are bent. No source was found for the sizes: they are estimates.
/// </summary>
/// <param name="Fields">Metres that the middle of a field lies in front of or behind its edges, at most.</param>
/// <param name="Dents">Metres that the deepest dents are deep.</param>
public readonly record struct SheetMetal(double Fields, double Dents)
{
    private const double Starts = 0.45, Full = 0.75; // of the age

    public static SheetMetal Of(BodyShell shell, double age)
    {
        var x = Math.Clamp((age - Starts) / (Full - Starts), 0, 1);
        var much = x * x * (3 - 2 * x);
        return shell switch
        {
            BodyShell.Ribbed => new(0.0004 * much, 0.002 * much),
            BodyShell.Aluminium => new(0, 0.0015 * much),
            _ => new(0.005 * much, 0.005 * much),
        };
    }
}
