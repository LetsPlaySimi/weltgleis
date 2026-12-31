using System.Text.RegularExpressions;
using Weltgleis.Core.Variables;

namespace Weltgleis.Core.Cabin;

/// <summary>A text on a sign. Places and sizes are in pixels from the top left corner.</summary>
public sealed record SignText
{
    /// <summary>On the line that the letters stand on.</summary>
    public required double[] At { get; init; }
    /// <summary>With values in curly brackets.</summary>
    public required string Text { get; init; }
    public double Size { get; init; } = 16;
    public TextAlign Align { get; init; }
    /// <summary>A longer text is made smaller until it fits into this width.</summary>
    public double? Width { get; init; }
    /// <summary>That of the sign if left out.</summary>
    public string? Colour { get; init; }
    /// <summary>A formula: only shown while it is true.</summary>
    public string? When { get; init; }
}

/// <summary>
/// A sign on the outside of a vehicle that says where the train goes: one of the signs in vehicle.json. See docs/train-format.md.
/// </summary>
public sealed partial record VehicleSign
{
    /// <summary>The parts at the ends, which are dark where another vehicle is coupled.</summary>
    public const string Front = "sign_front", Rear = "sign_rear";
    private const int MostSigns = 20, MostTexts = 50, MostPixels = 2048, MostDots = 512;

    /// <summary>The name of the objects in the model.</summary>
    public required string Part { get; init; }
    /// <summary>Width and height in pixels.</summary>
    public required int[] Size { get; init; }
    /// <summary>Whether every pixel is a light of its own, as on an LED or flip-dot sign.</summary>
    public bool Dots { get; init; }
    public string Background { get; init; } = "#000000";
    public string Colour { get; init; } = "#ffffff";
    public required SignText[] Texts { get; init; }

    [GeneratedRegex("^sign_[a-z0-9_]{1,50}$")]
    private static partial Regex NamePattern();

    [GeneratedRegex("^#[0-9a-f]{6}$")]
    private static partial Regex ColourPattern();

    /// <summary>What is wrong with the signs of a vehicle. Whether formulas make sense shows when a <see cref="Sign"/> is made.</summary>
    public static IReadOnlyList<string> Problems(IReadOnlyList<VehicleSign> signs)
    {
        var problems = new List<string>();
        void Need(bool good, string problem)
        {
            if (!good && problems.Count < 50) problems.Add(problem);
        }
        bool Within(double number, double least, double most) => number >= least && number <= most;

        Need(signs.Count <= MostSigns, "There are too many signs.");
        Need(signs.All(s => s is not null) && signs.DistinctBy(s => s?.Part).Count() == signs.Count, "Two signs are the same part. Copies of a part need only one description.");
        foreach (var sign in signs.OfType<VehicleSign>())
        {
            var name = $"The sign {sign.Part}";
            Need(NamePattern().IsMatch(sign.Part), $"{name}: parts are called like sign_front or sign_side.");
            Need(CabDefinition.PartOf(sign.Part) == sign.Part, $"{name}: the name must not end with a number of three digits, which marks a copy.");
            var most = sign.Dots ? MostDots : MostPixels;
            Need(sign.Size is { Length: 2 } size && size.All(s => s >= 5 && s <= most), $"{name}: the size has to be between 5 and {most} pixels.");
            Need(ColourPattern().IsMatch(sign.Background) && ColourPattern().IsMatch(sign.Colour), $"{name}: colours have to be like #1a2b3c.");
            Need(sign.Texts is { Length: > 0 and <= MostTexts } && sign.Texts.All(t => t is not null), $"{name} needs at least one text and at most {MostTexts}.");
            foreach (var text in sign.Texts?.OfType<SignText>() ?? [])
            {
                Need(text.At is { Length: 2 } at && at.All(a => Within(a, -MostPixels, 2 * MostPixels)), $"{name}: \"{text.Text}\" has an impossible place.");
                Need(Within(text.Size, 4, 500) && (text.Width is null || Within(text.Width.Value, 1, MostPixels)), $"{name}: \"{text.Text}\" has an impossible size.");
                Need(text.Colour is null || ColourPattern().IsMatch(text.Colour), $"{name}: colours have to be like #1a2b3c.");
            }
        }
        return problems;
    }
}

/// <summary>A sign that is connected to the variables of the simulation.</summary>
public sealed class Sign
{
    /// <summary>A text as it is to be drawn.</summary>
    public readonly record struct Line(SignText Definition, string Text, string Colour);

    private readonly (SignText Definition, Func<string> Text, Func<double> IsShown)[] _texts;

    /// <exception cref="CabException">A formula is wrong or uses something that does not exist.</exception>
    public Sign(VehicleSign definition, VariableRegistry registry)
    {
        Definition = definition;
        _texts = definition.Texts.Select(t => (t, TextTemplate.Parse(t.Text).Bind(registry), t.When is null ? () => 1 : Expression.Parse(t.When).Bind(registry))).ToArray();
        Update();
    }

    public VehicleSign Definition { get; }
    /// <summary>What is on it since the last <see cref="Update"/>.</summary>
    public IReadOnlyList<Line> Lines { get; private set; } = [];

    /// <summary>Looks what it has to show now. Returns whether that is something else than before.</summary>
    public bool Update()
    {
        var now = _texts.Where(t => t.IsShown() != 0).Select(t => new Line(t.Definition, t.Text().Trim(), t.Definition.Colour ?? Definition.Colour)).Where(l => l.Text.Length > 0).ToArray();
        if (now.SequenceEqual(Lines)) return false;
        Lines = now;
        return true;
    }

    /// <summary>
    /// Whether a sign is lit. Those at the ends are not where another vehicle is coupled to that end.
    /// </summary>
    /// <param name="place">Of the vehicle in the train, counted from 0 at the head.</param>
    /// <param name="turned">Whether its rear is in front.</param>
    public static bool IsLit(string part, int place, int vehicles, bool turned) => part switch
    {
        VehicleSign.Front => turned ? place == vehicles - 1 : place == 0,
        VehicleSign.Rear => turned ? place == 0 : place == vehicles - 1,
        _ => true,
    };
}
