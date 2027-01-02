using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Weltgleis.Core.Cabin;

// The file cab.json: what the parts of a cab do. See docs/cab-format.md.

/// <summary>An axis of a part as Blender shows it: Z is up as long as the part is not turned.</summary>
public enum Axis { X, Y, Z }

/// <summary>How a part moves with a value: turned by degrees or moved by metres, for each value in between the points.</summary>
/// <param name="Points">Pairs of a value and an angle or a distance, with rising values.</param>
public sealed record Motion(Axis Axis, double[][] Points)
{
    public double At(double value)
    {
        if (value <= Points[0][0]) return Points[0][1];
        for (var i = 1; i < Points.Length; i++)
            if (value <= Points[i][0])
                return Points[i - 1][1] + (Points[i][1] - Points[i - 1][1]) * (value - Points[i - 1][0]) / (Points[i][0] - Points[i - 1][0]);
        return Points[^1][1];
    }
}

/// <summary>What happens when something is pressed: a variable gets a value, or a screen shows another page.</summary>
/// <param name="To">A formula, "1" if left out.</param>
/// <param name="Screen">Which screen shows the page. Can be left out for buttons that belong to a screen.</param>
public sealed record CabAction(string? Set = null, string? To = null, string? Page = null, string? Screen = null);

/// <summary>A value that only this cab has, such as the position of the wipers. It is registered as cab.own.NAME.</summary>
public sealed record OwnVariable(string Name, double Min = 0, double Max = 1, double Start = 0, bool Whole = true, string Unit = "")
{
    public const string Prefix = "cab.own.";
}

public enum ControlKind
{
    /// <summary>Is dragged with the mouse and stays where it is left.</summary>
    Lever,
    /// <summary>Goes to its next position with every click.</summary>
    Switch,
    /// <summary>Does something when it is pressed, and maybe something else when it is let go.</summary>
    Button,
}

/// <summary>A part that the driver can use.</summary>
public sealed record CabControl
{
    /// <summary>The name of the object in the model.</summary>
    public required string Part { get; init; }
    public required ControlKind Kind { get; init; }
    /// <summary>What it is called when the mouse points at it.</summary>
    public string Name { get; init; } = "";
    /// <summary>What a lever or switch changes.</summary>
    public string? Variable { get; init; }
    /// <summary>The values that a switch goes through, 0 and 1 if left out. A lever clicks into place at them.</summary>
    public double[]? Positions { get; init; }
    /// <summary>Whether a lever goes back to the first of its positions when it is let go.</summary>
    public bool Springs { get; init; }
    public CabAction[] Press { get; init; } = [];
    public CabAction[] Release { get; init; } = [];
    /// <summary>How it moves with its value. For buttons the value is 1 while they are pressed.</summary>
    public Motion? Turn { get; init; }
    public Motion? Slide { get; init; }
}

/// <summary>A part that shows a value by moving, such as a needle.</summary>
public sealed record CabGauge(string Part, string Value, Motion? Turn = null, Motion? Slide = null);

/// <summary>A part that lights up.</summary>
/// <param name="On">A formula. The light is as bright as its value, from 0 to 1.</param>
public sealed record CabLamp(string Part, string On, string Colour = "#ffffff", bool Blink = false);

/// <summary>One thing on a screen. Places and sizes are in pixels from the top left corner.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(TextElement), "text")]
[JsonDerivedType(typeof(BoxElement), "box")]
[JsonDerivedType(typeof(LineElement), "line")]
[JsonDerivedType(typeof(BarElement), "bar")]
[JsonDerivedType(typeof(DialElement), "dial")]
[JsonDerivedType(typeof(PictureElement), "picture")]
[JsonDerivedType(typeof(ButtonElement), "button")]
public abstract record ScreenElement
{
    /// <summary>The middle of a dial, the reference point of a text, otherwise the top left corner.</summary>
    public required double[] At { get; init; }
    /// <summary>A formula: only shown while it is true.</summary>
    public string? When { get; init; }
    public bool Blink { get; init; }
    public string Colour { get; init; } = "#ffffff";
}

public enum TextAlign { Left, Centre, Right }

public sealed record TextElement : ScreenElement
{
    /// <summary>With values in curly brackets.</summary>
    public required string Text { get; init; }
    public double Size { get; init; } = 20;
    public TextAlign Align { get; init; }
}

/// <summary>A filled rectangle, or a frame if it has a line width.</summary>
public sealed record BoxElement : ScreenElement
{
    public required double[] Size { get; init; }
    public double Line { get; init; }
    public double Round { get; init; }
}

/// <summary>A line through several points, or the area inside them.</summary>
public sealed record LineElement : ScreenElement
{
    /// <summary>Relative to At.</summary>
    public required double[][] Points { get; init; }
    public double Line { get; init; } = 2;
    public bool Filled { get; init; }
}

public sealed record BarElement : ScreenElement
{
    public required double[] Size { get; init; }
    public required string Value { get; init; }
    public double Min { get; init; }
    /// <summary>A formula, because it may depend on the train.</summary>
    public string Max { get; init; } = "1";
    /// <summary>Grows from the left to the right instead of upwards.</summary>
    public bool Across { get; init; }
    /// <summary>Grows from the other end.</summary>
    public bool Reverse { get; init; }
}

/// <summary>A second pointer at the edge of a dial.</summary>
public sealed record DialMark(string Value, string Colour = "#ffffff", string? When = null);

public sealed record DialElement : ScreenElement
{
    public required double Radius { get; init; }
    public required string Value { get; init; }
    public double Min { get; init; }
    public required double Max { get; init; }
    /// <summary>Degrees clockwise from the top at the smallest and the largest value.</summary>
    public double From { get; init; } = -135;
    public double To { get; init; } = 135;
    /// <summary>Distance between two short lines, and between two numbers. 0 for none.</summary>
    public double Step { get; init; }
    public double Numbers { get; init; }
    public double NumberSize { get; init; } = 18;
    public string NeedleColour { get; init; } = "#ffffff";
    public DialMark[] Marks { get; init; } = [];
}

public sealed record PictureElement : ScreenElement
{
    public required double[] Size { get; init; }
    /// <summary>In the folder cab/ of the vehicle, such as "cab/pantograph.png".</summary>
    public required string File { get; init; }
}

/// <summary>A place to press on a touch screen.</summary>
public sealed record ButtonElement : ScreenElement
{
    public required double[] Size { get; init; }
    public required CabAction[] Press { get; init; }
    public CabAction[] Release { get; init; } = [];
    public string Text { get; init; } = "";
    public double TextSize { get; init; } = 20;
    public string Background { get; init; } = "#303840";
}

public sealed record ScreenPage
{
    public ScreenElement[] Elements { get; init; } = [];
    /// <summary>What the buttons around the screen do while this page is shown, by the names of their parts.</summary>
    public Dictionary<string, CabAction[]> Keys { get; init; } = [];
}

/// <summary>A part that is a screen. The page is a variable as well: cab.screen.ID.page, counted from 0.</summary>
/// <summary>Where a tablet with the timetable may lie. The game brings the tablet itself.</summary>
/// <param name="At">The middle of its lower edge, in metres from the origin of the cab, in the axes of Blender.</param>
/// <param name="Lean">How far its upper edge is raised, in degrees. 0 is flat.</param>
/// <param name="Turn">Degrees anticlockwise, seen from above.</param>
public sealed record CabTablet(double[] At, double Lean = 0, double Turn = 0);

public sealed record CabScreen
{
    public required string Part { get; init; }
    public required string Id { get; init; }
    /// <summary>Width and height in pixels.</summary>
    public required int[] Size { get; init; }
    public string Background { get; init; } = "#05080c";
    /// <summary>A formula: the screen is dark while it is not true.</summary>
    public string? On { get; init; }
    /// <summary>The first page is shown at the start.</summary>
    public required OrderedDictionary<string, ScreenPage> Pages { get; init; }
    /// <summary>What is on every page, below the rest.</summary>
    public ScreenElement[] Always { get; init; } = [];

    public string PageVariable => $"cab.screen.{Id}.page";
}

public sealed partial record CabDefinition
{
    public const int CurrentFormat = 1;
    public const string FileName = "cab.json";
    private const int MostThings = 500, MostPixels = 2048;

    public required int Format { get; init; }
    /// <summary>The part at the eyes of the driver.</summary>
    public string Eye { get; init; } = "driver_eye";
    public OwnVariable[] Variables { get; init; } = [];
    public CabControl[] Controls { get; init; } = [];
    public CabGauge[] Gauges { get; init; } = [];
    public CabLamp[] Lamps { get; init; } = [];
    public CabScreen[] Screens { get; init; } = [];
    public CabTablet? Tablet { get; init; }
    /// <summary>
    /// The texts on the screens in other languages: for each language, such as "de", the text as it is above and what stands there instead.
    /// Which language a train speaks is up to its livery.
    /// </summary>
    public Dictionary<string, Dictionary<string, string>> Languages { get; init; } = [];

    [GeneratedRegex("^[a-z][a-z0-9_]{0,59}$")]
    private static partial Regex NamePattern();

    [GeneratedRegex("^#[0-9a-f]{6}([0-9a-f]{2})?$")]
    private static partial Regex ColourPattern();

    [GeneratedRegex("^cab/[a-z0-9][a-z0-9_-]{0,59}\\.png$")]
    private static partial Regex PicturePattern();

    [GeneratedRegex("^[a-z]{2}$")]
    private static partial Regex LanguagePattern();

    // The number that Blender adds to a copy, which is ".001" there and "_001" in the game.
    [GeneratedRegex("[._][0-9]{3}$")]
    private static partial Regex CopyPattern();

    public static bool IsLanguage(string language) => LanguagePattern().IsMatch(language);

    public static bool IsPicture(string path) => PicturePattern().IsMatch(path);

    /// <summary>Whether an object of a model is the part with this name. The second cab usually has copies with a number behind the name.</summary>
    public static bool IsPart(string node, string part) => node == part || PartOf(node) == part;

    /// <summary>The name of a part without the number that marks a copy.</summary>
    public static string PartOf(string node) => CopyPattern().Replace(node, "");

    /// <param name="strict">Refuses what this version does not know. The game itself skips it.</param>
    public static CabDefinition FromJson(string json, bool strict = false)
    {
        var cab = JsonSerializer.Deserialize(json, (strict ? Strict : Loose).Of<CabDefinition>()) ?? throw new JsonException("The file is empty.");
        return cab.Format == CurrentFormat ? cab : throw new JsonException($"Unsupported cab format {cab.Format}. A newer version of the game may know it.");
    }

    private static readonly JsonSerializerOptions Loose = Options(false), Strict = Options(true);

    private static JsonSerializerOptions Options(bool strict) => new()
    {
        TypeInfoResolver = CoreJson.Default,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        AllowOutOfOrderMetadataProperties = true,
        RespectNullableAnnotations = true,
        UnmappedMemberHandling = strict ? JsonUnmappedMemberHandling.Disallow : JsonUnmappedMemberHandling.Skip,
        Converters = { CoreJson.Named<Axis>(), CoreJson.Named<ControlKind>(), CoreJson.Named<TextAlign>() },
    };

    /// <summary>The names of all parts that the model has to have.</summary>
    public IEnumerable<string> Parts() => new[] { Eye }.Concat(Controls.Select(c => c.Part)).Concat(Gauges.Select(g => g.Part)).Concat(Lamps.Select(l => l.Part))
        .Concat(Screens.SelectMany(s => s.Pages.Values.SelectMany(p => p.Keys.Keys).Append(s.Part))).Distinct();

    /// <summary>The pictures that the screens show.</summary>
    public IEnumerable<string> Pictures() => Elements().OfType<PictureElement>().Select(p => p.File).Distinct();

    private IEnumerable<ScreenElement> Elements() => Screens.SelectMany(s => s.Pages.Values.SelectMany(p => p.Elements).Concat(s.Always));

    /// <summary>The same cab with the texts on its screens in another language. What has no translation stays as it is.</summary>
    public CabDefinition In(string? language)
    {
        if (language is null || !Languages.TryGetValue(language, out var words)) return this;
        ScreenElement[] Translate(ScreenElement[] elements) => elements.Select(e => e switch
        {
            TextElement text => text with { Text = words.GetValueOrDefault(text.Text, text.Text) },
            ButtonElement button => button with { Text = words.GetValueOrDefault(button.Text, button.Text) },
            _ => e,
        }).ToArray();
        return this with
        {
            Screens = Screens.Select(screen => screen with
            {
                Always = Translate(screen.Always),
                Pages = new(screen.Pages.Select(p => KeyValuePair.Create(p.Key, p.Value with { Elements = Translate(p.Value.Elements) }))),
            }).ToArray(),
        };
    }

    /// <summary>What is wrong with the values themselves. Whether formulas make sense shows when a <see cref="Cab"/> is made.</summary>
    public IReadOnlyList<string> Problems()
    {
        var problems = new List<string>();
        void Need(bool good, string problem)
        {
            if (!good && problems.Count < 50) problems.Add(problem);
        }
        bool Good(double number) => double.IsFinite(number) && Math.Abs(number) <= 1e9;
        bool Pair(double[]? place) => place is { Length: 2 } && place.All(Good);
        bool Size(double[]? size) => Pair(size) && size!.All(s => s is > 0 and <= MostPixels);
        void Moves(string what, Motion? motion)
        {
            if (motion is null) return;
            Need(motion.Points is { Length: >= 2 and <= 50 } points && points.All(Pair) && points.Zip(points.Skip(1)).All(p => p.First[0] < p.Second[0]),
                $"{what}: a movement needs at least two points [value, angle or distance] with rising values.");
        }
        void Colour(string what, params string[] colours) => Need(colours.All(ColourPattern().IsMatch), $"{what}: colours have to be like #1a2b3c.");
        void Acts(string what, CabAction[] actions, CabScreen? own)
        {
            foreach (var action in actions)
            {
                Need(action.Set is null != action.Page is null, $"{what}: an action either sets a variable or shows a page.");
                if (action.Page is null) continue;
                var screen = action.Screen is null ? own : Screens.FirstOrDefault(s => s.Id == action.Screen);
                Need(screen is not null && screen.Pages.ContainsKey(action.Page), $"{what}: there is no page {action.Page}{(screen is null ? ", or it is not clear on which screen" : $" on the screen {screen.Id}")}.");
            }
        }

        foreach (var part in Parts()) Need(NamePattern().IsMatch(part) && !CopyPattern().IsMatch(part), $"{part}: names of parts have small letters, digits and _, and do not end with a number of three digits.");
        foreach (var own in Variables) Need(NamePattern().IsMatch(own.Name) && Good(own.Min) && Good(own.Max) && own.Min < own.Max && own.Start >= own.Min && own.Start <= own.Max, $"The variable {own.Name} is impossible.");
        Need(Variables.DistinctBy(v => v.Name).Count() == Variables.Length, "Two variables have the same name.");
        Need(Controls.DistinctBy(c => c.Part).Count() == Controls.Length, "Two controls are the same part.");
        Need(Variables.Length + Controls.Length + Gauges.Length + Lamps.Length <= MostThings && Screens.Length <= 10, "There are too many things in this cab.");
        foreach (var control in Controls)
        {
            Moves(control.Part, control.Turn);
            Moves(control.Part, control.Slide);
            Acts(control.Part, [.. control.Press, .. control.Release], null);
            Need(control.Kind == ControlKind.Button == control.Variable is null, $"{control.Part}: a lever or switch needs a variable, a button has actions instead.");
            Need(control.Kind != ControlKind.Lever || control.Turn is not null || control.Slide is not null, $"{control.Part}: a lever has to turn or slide.");
            Need(control.Positions is null || control.Positions.Length is >= 1 and <= 50 && control.Positions.All(Good), $"{control.Part}: the positions are impossible.");
            Need(!control.Springs || control.Positions is not null, $"{control.Part}: a lever that springs back needs positions, the first of which is where it goes.");
        }
        foreach (var gauge in Gauges)
        {
            Moves(gauge.Part, gauge.Turn);
            Moves(gauge.Part, gauge.Slide);
            Need(gauge.Turn is not null || gauge.Slide is not null, $"{gauge.Part}: a gauge has to turn or slide.");
        }
        foreach (var lamp in Lamps) Colour(lamp.Part, lamp.Colour);

        Need(Tablet is null || Tablet.At is { Length: 3 } at && at.All(a => Math.Abs(a) <= 50) && Tablet.Lean is >= 0 and <= 90 && Math.Abs(Tablet.Turn) <= 180,
            "The tablet has an impossible place.");
        Need(Languages.Count <= 50 && Languages.Keys.All(IsLanguage), "Languages have to be called like de or cs.");
        var texts = Elements().Select(e => e is TextElement text ? text.Text : (e as ButtonElement)?.Text).ToHashSet();
        foreach (var (language, words) in Languages)
            foreach (var word in words.Keys) Need(texts.Contains(word), $"The language {language} has a translation for \"{word}\", which is on no screen.");

        Need(Screens.DistinctBy(s => s.Id).Count() == Screens.Length, "Two screens have the same id.");
        foreach (var screen in Screens)
        {
            var name = $"The screen {screen.Id}";
            Need(NamePattern().IsMatch(screen.Id), $"{name}: ids have small letters, digits and _.");
            Need(screen.Size is { Length: 2 } && screen.Size.All(s => s is >= 16 and <= MostPixels), $"{name}: the size has to be between 16 and {MostPixels} pixels.");
            Need(screen.Pages.Count is > 0 and <= 50, $"{name} needs at least one page.");
            Need(screen.Pages.Values.Sum(p => p.Elements.Length) + screen.Always.Length <= 10 * MostThings, $"{name} has too many elements.");
            Colour(name, screen.Background);
            foreach (var (page, content) in screen.Pages)
                foreach (var (key, actions) in content.Keys)
                {
                    Acts($"{name}, page {page}, key {key}", actions, screen);
                    Need(Controls.All(c => c.Part != key), $"{key} is a control and a key of the screen {screen.Id}.");
                }
            foreach (var (page, elements) in screen.Pages.Select(p => (p.Key, p.Value.Elements)).Append(("always", screen.Always)))
                for (var i = 0; i < elements.Length; i++) Element($"{name}, {page} {i + 1}", elements[i], screen);
        }
        return problems;

        void Element(string what, ScreenElement element, CabScreen screen)
        {
            Need(Pair(element.At), $"{what} has an impossible place.");
            Colour(what, element.Colour);
            switch (element)
            {
                case TextElement text:
                    Need(text.Size is >= 4 and <= 500, $"{what}: the size of the text is impossible.");
                    break;
                case BoxElement box:
                    Need(Size(box.Size) && box.Line is >= 0 and <= 100 && box.Round is >= 0 and <= 1000, $"{what} has an impossible size.");
                    break;
                case LineElement line:
                    Need(line.Points is { Length: >= 2 and <= 200 } && line.Points.All(Pair) && (!line.Filled || line.Points.Length >= 3) && line.Line is > 0 and <= 100, $"{what} has impossible points.");
                    break;
                case BarElement bar:
                    Need(Size(bar.Size) && Good(bar.Min), $"{what} has an impossible size.");
                    break;
                case DialElement dial:
                    Need(dial.Radius is >= 5 and <= MostPixels && dial.Min < dial.Max && Math.Abs(dial.From) <= 360 && Math.Abs(dial.To) <= 360 && dial.NumberSize is >= 4 and <= 500, $"{what} has an impossible size.");
                    // Each line is drawn, so there must not be endlessly many.
                    foreach (var step in new[] { dial.Step, dial.Numbers }) Need(step == 0 || step > 0 && (dial.Max - dial.Min) / step <= 500, $"{what} has too many lines or numbers.");
                    Colour(what, [dial.NeedleColour, .. dial.Marks.Select(m => m.Colour)]);
                    break;
                case PictureElement picture:
                    Need(Size(picture.Size) && IsPicture(picture.File), $"{what}: pictures are called like cab/arrow.png.");
                    break;
                case ButtonElement button:
                    Need(Size(button.Size) && button.TextSize is >= 4 and <= 500, $"{what} has an impossible size.");
                    Colour(what, button.Background);
                    Acts(what, [.. button.Press, .. button.Release], screen);
                    break;
            }
        }
    }
}
