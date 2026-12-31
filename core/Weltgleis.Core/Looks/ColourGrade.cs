namespace Weltgleis.Core.Looks;

/// <summary>
/// Colours the finished picture. The engine looks every pixel up in a cube of colours, which is made here. All values are those of the
/// screen (sRGB) from 0 to 1. The numbers are chosen by eye.
/// </summary>
public static class ColourGrade
{
    /// <summary>Colours along each edge of the cube. The engine mixes those in between.</summary>
    public const int Size = 33;

    /// <param name="Red">Gain of red in the bright parts, and in the same way for the others.</param>
    /// <param name="Lift">Added to black, for each colour.</param>
    /// <param name="Contrast">1 leaves it as it is, more makes dark parts darker and bright ones brighter.</param>
    /// <param name="Saturation">0 is grey, 1 leaves it as it is.</param>
    private readonly record struct Recipe(double Red, double Green, double Blue, (double R, double G, double B) Lift, double Contrast, double Saturation);

    private static Recipe Of(ColourLook look) => look switch
    {
        ColourLook.Warm => new(1.04, 1.0, 0.91, (0.006, 0.002, 0), 1.04, 1.06),
        ColourLook.Cold => new(0.93, 0.99, 1.04, (0, 0.003, 0.01), 1.04, 0.9),
        // Cool shadows, warm lights and more contrast, as on film for the cinema.
        ColourLook.Film => new(1.03, 1.0, 0.94, (0, 0.008, 0.016), 1.16, 0.94),
        // A slide that has lain in the sun for years.
        ColourLook.Faded => new(1.0, 0.95, 0.85, (0.06, 0.045, 0.04), 0.88, 0.72),
        _ => new(1, 1, 1, (0, 0, 0), 1, 1),
    };

    /// <summary>What becomes of a colour.</summary>
    public static (double R, double G, double B) Apply(ColourLook look, double r, double g, double b)
    {
        if (look == ColourLook.Neutral) return (r, g, b);
        var recipe = Of(look);
        // Rec. 709
        var grey = 0.2126 * r + 0.7152 * g + 0.0722 * b;
        double Channel(double value, double gain, double lift)
        {
            value = grey + (value - grey) * recipe.Saturation;
            value = Curve(Math.Clamp(value, 0, 1), recipe.Contrast);
            return Math.Clamp(lift + value * (gain - lift), 0, 1);
        }
        return (Channel(r, recipe.Red, recipe.Lift.R), Channel(g, recipe.Green, recipe.Lift.G), Channel(b, recipe.Blue, recipe.Lift.B));
    }

    /// <summary>An S through black, the middle and white, so that nothing is cut off.</summary>
    private static double Curve(double value, double contrast) =>
        value < 0.5 ? 0.5 * Math.Pow(2 * value, contrast) : 1 - 0.5 * Math.Pow(2 * (1 - value), contrast);

    /// <summary>The cube as slices of blue, each with rows of green and columns of red: three bytes for each colour.</summary>
    public static byte[][] Cube(ColourLook look)
    {
        var slices = new byte[Size][];
        for (var b = 0; b < Size; b++)
        {
            var slice = slices[b] = new byte[Size * Size * 3];
            for (var g = 0; g < Size; g++)
                for (var r = 0; r < Size; r++)
                {
                    var (red, green, blue) = Apply(look, r / (Size - 1.0), g / (Size - 1.0), b / (Size - 1.0));
                    var at = (g * Size + r) * 3;
                    (slice[at], slice[at + 1], slice[at + 2]) = (Byte(red), Byte(green), Byte(blue));
                }
        }
        return slices;
    }

    private static byte Byte(double value) => (byte)Math.Round(value * 255);
}
