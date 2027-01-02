using System.Globalization;

namespace Weltgleis.Core.Interface;

/// <summary>Where things stand on the display over the game, and how distances are written there.</summary>
public static class DisplayLayout
{
    /// <summary>How far the line of the track ahead reaches, in metres. What is farther away waits at its end.</summary>
    public const double Reach = 4000;

    /// <summary>The last figure of a speedometer with steps of 20 km/h.</summary>
    /// <param name="fastest">What the train may do at most in km/h, 0 if that is unknown.</param>
    public static double LastFigure(double fastest) => fastest <= 0 ? 160 : Math.Max(80, Math.Ceiling(fastest / 20 - 1e-6) * 20);

    /// <summary>The place on the line, from 0 to 1. Near things get more room than far ones.</summary>
    public static double Along(double distance) => Math.Sqrt(Math.Clamp(distance / Reach, 0, 1));

    /// <summary>Moves places apart until there is a gap between all of them. They keep their order and stay between first and last if there is room.</summary>
    /// <param name="places">In ascending order.</param>
    public static void Spread(Span<double> places, double gap, double first, double last)
    {
        for (var i = 0; i < places.Length; i++) places[i] = Math.Max(places[i], i == 0 ? first : places[i - 1] + gap);
        for (var i = places.Length - 1; i >= 0; i--) places[i] = Math.Min(places[i], i == places.Length - 1 ? last : places[i + 1] - gap);
    }

    /// <summary>A distance as short as a driver needs it: to the metre only when it is close.</summary>
    public static string Write(double metres) => Math.Abs(metres) switch
    {
        < 99.5 => string.Create(CultureInfo.InvariantCulture, $"{Math.Round(metres) + 0.0:0} m"),
        < 995 => string.Create(CultureInfo.InvariantCulture, $"{Math.Round(metres / 10) * 10:0} m"),
        < 99_950 => string.Create(CultureInfo.InvariantCulture, $"{metres / 1000:0.0} km"),
        _ => string.Create(CultureInfo.InvariantCulture, $"{metres / 1000:0} km"),
    };
}
