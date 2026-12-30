namespace Weltgleis.Geo.Packs;

public enum ObjectShape { Point, Line, Area }

/// <summary>The properties that a kind of object can have besides its place.</summary>
public enum ObjectField { Up, Width, Depth, Height, Roof, Scale }

/// <summary>A property in numbers with its usual value and its limits, in metres.</summary>
public sealed record NumberField(ObjectField Field, double Default, double Min, double Max);

/// <summary>A kind of object that can be placed.</summary>
/// <param name="Colour">The usual colour, or null if it cannot be changed.</param>
/// <param name="Text">The usual text, or null if it has none.</param>
/// <param name="File">Endings of the files it can show, or null.</param>
/// <param name="Clearance">Metres around it without trees.</param>
public sealed record ObjectKind(string Id, string Name, string Group, ObjectShape Shape, NumberField[] Numbers, string? Colour = null,
    string? Text = null, bool HasSurface = false, string[]? File = null, double Clearance = 1)
{
    public double Number(PackObject of, ObjectField field) => ObjectCatalog.Get(of, field)
        ?? Numbers.FirstOrDefault(n => n.Field == field)?.Default ?? 0;

    public string ColourOf(PackObject of) => of.Colour ?? Colour ?? "#808080";
}

/// <summary>
/// Everything that can be placed. The editor, the check and the drawing all go by this list. The shapes are plain
/// placeholders, their usual sizes are estimates.
/// </summary>
public static class ObjectCatalog
{
    private static NumberField Number(ObjectField field, double normal, double min, double max) => new(field, normal, min, max);
    private static NumberField Up(double normal = 0) => Number(ObjectField.Up, normal, -50, 200);
    private static NumberField Width(double normal, double min = 0.05, double max = 200) => Number(ObjectField.Width, normal, min, max);
    private static NumberField Depth(double normal, double min = 0.05, double max = 200) => Number(ObjectField.Depth, normal, min, max);
    private static NumberField Height(double normal, double min = 0.05, double max = 150) => Number(ObjectField.Height, normal, min, max);

    public static IReadOnlyList<ObjectKind> All { get; } =
    [
        new("platform", "Platform", "Station", ObjectShape.Line, [Up(0.76), Width(4, 1, 30)], "#85827d"),
        new("canopy", "Platform roof", "Station", ObjectShape.Line, [Up(0.76), Width(4, 1, 30), Height(3.5, 2, 15)], "#666b70"),
        new("shelter", "Shelter", "Station", ObjectShape.Point, [Up(), Width(4, 1, 20), Depth(1.5, 0.5, 5), Height(2.5, 1.5, 5)], "#666b70"),
        new("sign", "Sign", "Station", ObjectShape.Point, [Up(), Height(2.7, 0.5, 12)], "#123f8c", "Station"),
        new("bench", "Bench", "Station", ObjectShape.Point, [Up(), Width(1.8, 0.5, 10)], "#6e4b2f"),
        new("clock", "Clock", "Station", ObjectShape.Point, [Up(), Height(3, 1, 10)], "#e8e8e4"),
        new("lamp", "Lamp", "Station", ObjectShape.Point, [Up(), Height(5, 2, 30)], "#5c636a"),
        new("bin", "Bin", "Station", ObjectShape.Point, [Up()], "#4d5358"),
        new("machine", "Ticket machine", "Station", ObjectShape.Point, [Up()], "#a3282d"),
        new("stairs", "Stairs", "Station", ObjectShape.Point, [Up(), Width(2.4, 0.6, 30), Depth(4.5, 0.5, 60), Height(2.5, 0.1, 30)], "#8d8a84"),
        new("ramp", "Ramp", "Station", ObjectShape.Point, [Up(), Width(2.4, 0.6, 30), Depth(12, 0.5, 120), Height(0.76, 0.05, 30)], "#8d8a84"),

        new("building", "Building", "Buildings and walls", ObjectShape.Point, [Up(), Width(12, 1), Depth(9, 1), Height(6), Number(ObjectField.Roof, 3, 0, 60)], "#d6cdb8"),
        new("block", "Block", "Buildings and walls", ObjectShape.Point, [Up(), Width(1), Depth(1), Height(1)], "#96948f"),
        new("wall", "Wall", "Buildings and walls", ObjectShape.Line, [Up(), Width(0.3, 0.05, 5), Height(2, 0.1, 30)], "#8a7a6b"),
        new("fence", "Fence", "Buildings and walls", ObjectShape.Line, [Up(), Height(1.2, 0.3, 6)], "#6b7075"),

        new("road", "Road", "Ground", ObjectShape.Line, [Width(5, 0.8, 40)], HasSurface: true),
        new("paving", "Paved area", "Ground", ObjectShape.Area, [Up()], HasSurface: true, Colour: "#8c8a85", Clearance: 0),

        new("tree", "Tree", "Nature", ObjectShape.Point, [Up(), Height(12, 1, 60)], Clearance: 0),
        new("conifer", "Conifer", "Nature", ObjectShape.Point, [Up(), Height(15, 1, 60)], Clearance: 0),
        new("bush", "Bush", "Nature", ObjectShape.Point, [Up(), Height(1.5, 0.3, 6)], Clearance: 0),
        new("hedge", "Hedge", "Nature", ObjectShape.Line, [Up(), Width(0.8, 0.2, 5), Height(1.5, 0.3, 8)], "#3b5a26"),

        new("model", "Own model", "Own files", ObjectShape.Point, [Up(), Number(ObjectField.Scale, 1, 0.001, 1000)], File: [".glb"]),
        new("picture", "Own picture", "Own files", ObjectShape.Point, [Up(), Width(3, 0.05, 60), Height(2, 0.05, 40)], File: [".png", ".jpg", ".webp"], Clearance: 0),

        new(Signal, "Signal", "Railway", ObjectShape.Point, [], Clearance: 0),
    ];

    /// <summary>A signal in addition to those on the map. Its turn is the direction of travel, 0 is north.</summary>
    public const string Signal = "signal";

    private static readonly Dictionary<string, ObjectKind> ById = All.ToDictionary(k => k.Id);

    /// <summary>Null for a kind that only a newer version knows.</summary>
    public static ObjectKind? Find(string id) => ById.GetValueOrDefault(id);

    public static double? Get(PackObject of, ObjectField field) => field switch
    {
        ObjectField.Up => of.Up,
        ObjectField.Width => of.Width,
        ObjectField.Depth => of.Depth,
        ObjectField.Height => of.Height,
        ObjectField.Roof => of.Roof,
        _ => of.Scale,
    };

    public static PackObject With(PackObject of, ObjectField field, double value) => field switch
    {
        ObjectField.Up => of with { Up = value },
        ObjectField.Width => of with { Width = value },
        ObjectField.Depth => of with { Depth = value },
        ObjectField.Height => of with { Height = value },
        ObjectField.Roof => of with { Roof = value },
        _ => of with { Scale = value },
    };
}
