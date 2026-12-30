using System.IO.Compression;
using Weltgleis.Core.Network;

namespace Weltgleis.Core.Terrain;

/// <summary>What covers the ground. The numbers are stored in files, so new kinds go to the end.</summary>
public enum LandCover : byte
{
    Unknown, Meadow, Field, BroadleafForest, ConiferForest, MixedForest, Scrub, Heath, Wetland, Park, Gardens, Orchard,
    Vineyard, Town, Works, Sand, Rock,
}

/// <summary>What a building is for, as far as it changes how it looks. Stored in files like the land cover.</summary>
public enum BuildingUse : byte { House, Block, Hall, Shed, Church }

/// <summary>
/// A building as a box with a roof on it. The place is its middle, width and depth are its sides, in metres. Turned by
/// zero, the width runs east; a positive turn (radians) goes from east towards south. The ridge runs along the width.
/// </summary>
/// <param name="Height">Of the walls.</param>
/// <param name="Roof">Height of the roof above the walls, 0 for a flat one.</param>
public readonly record struct Building(double X, double Z, double Width, double Depth, double Turn, double Height, double Roof,
    BuildingUse Use);

/// <summary>
/// What stands and grows along a route: the land cover on a grid, buildings and single trees, in the local coordinates
/// of the route. Stored gzip-compressed, see docs/route-format.md.
/// </summary>
public sealed class Scenery
{
    private const string Magic = "WGSC";
    private const int CurrentFormat = 1;

    private readonly byte[] _cover;

    /// <param name="cover">One value for the middle of every cell, row by row from north to south.</param>
    public Scenery(double minX, double minZ, double cell, int columns, int rows, LandCover[] cover,
        IReadOnlyList<Building> buildings, IReadOnlyList<Point> trees)
        : this(minX, minZ, cell, columns, rows, cover.Select(c => (byte)c).ToArray(), buildings, trees) { }

    private Scenery(double minX, double minZ, double cell, int columns, int rows, byte[] cover,
        IReadOnlyList<Building> buildings, IReadOnlyList<Point> trees)
    {
        if (cover.Length != (long)columns * rows) throw new ArgumentException("The land cover does not fit the grid.");
        (MinX, MinZ, Cell, Columns, Rows, _cover, Buildings, Trees) = (minX, minZ, cell, columns, rows, cover, buildings, trees);
    }

    /// <summary>A route made before there was scenery.</summary>
    public static Scenery Empty { get; } = new(0, 0, 1, 1, 1, new LandCover[1], [], []);

    public double MinX { get; }
    public double MinZ { get; }
    public double Cell { get; }
    public int Columns { get; }
    public int Rows { get; }
    public IReadOnlyList<Building> Buildings { get; }
    /// <summary>Trees that are on the map one by one.</summary>
    public IReadOnlyList<Point> Trees { get; }

    /// <summary>The land cover at a place, unknown outside the grid.</summary>
    public LandCover CoverAt(double x, double z)
    {
        var (column, row) = ((int)Math.Floor((x - MinX) / Cell), (int)Math.Floor((z - MinZ) / Cell));
        return column < 0 || row < 0 || column >= Columns || row >= Rows ? LandCover.Unknown : (LandCover)_cover[row * Columns + column];
    }

    public void Write(Stream stream)
    {
        using var zip = new GZipStream(stream, CompressionLevel.SmallestSize, leaveOpen: true);
        using var writer = new BinaryWriter(zip);
        writer.Write(Magic.ToCharArray());
        writer.Write(CurrentFormat);
        writer.Write(MinX);
        writer.Write(MinZ);
        writer.Write(Cell);
        writer.Write(Columns);
        writer.Write(Rows);
        writer.Write(_cover);
        // All lengths in decimetres, a full turn is 65536.
        static int Place(double metres) => (int)Math.Round(metres * 10);
        static ushort Size(double metres) => (ushort)Math.Clamp(Math.Round(metres * 10), 0, ushort.MaxValue);
        writer.Write(Buildings.Count);
        foreach (var b in Buildings)
        {
            writer.Write(Place(b.X));
            writer.Write(Place(b.Z));
            writer.Write(Size(b.Width));
            writer.Write(Size(b.Depth));
            writer.Write(unchecked((ushort)(int)Math.Round(b.Turn / Math.Tau * 65536)));
            writer.Write(Size(b.Height));
            writer.Write(Size(b.Roof));
            writer.Write((byte)b.Use);
        }
        writer.Write(Trees.Count);
        foreach (var tree in Trees)
        {
            writer.Write(Place(tree.X));
            writer.Write(Place(tree.Z));
        }
    }

    public static Scenery Read(Stream stream)
    {
        using var zip = new GZipStream(stream, CompressionMode.Decompress, leaveOpen: true);
        using var reader = new BinaryReader(zip);
        if (new string(reader.ReadChars(4)) != Magic) throw new InvalidDataException("Not a scenery file.");
        if (reader.ReadInt32() is var format && format != CurrentFormat) throw new InvalidDataException($"Unsupported scenery format {format}.");
        var (minX, minZ, cell) = (reader.ReadDouble(), reader.ReadDouble(), reader.ReadDouble());
        var (columns, rows) = (reader.ReadInt32(), reader.ReadInt32());
        if (columns < 1 || rows < 1 || (long)columns * rows > 100_000_000 || !(cell > 0))
            throw new InvalidDataException("Scenery with impossible size.");
        var cover = reader.ReadBytes(columns * rows);
        if (cover.Length < columns * rows) throw new InvalidDataException("Scenery cut off in the land cover.");
        // A file from a newer version of the game may know more kinds.
        for (var i = 0; i < cover.Length; i++)
            if (!Enum.IsDefined((LandCover)cover[i])) cover[i] = (byte)LandCover.Unknown;

        int Count() => reader.ReadInt32() is >= 0 and <= 20_000_000 and var count ? count
            : throw new InvalidDataException("Scenery with an impossible number of things.");
        double Metres() => reader.ReadUInt16() / 10.0;
        // Lists that grow, so that a broken number does not ask for all the memory at once.
        var buildings = new List<Building>();
        for (var left = Count(); left > 0; left--)
        {
            var (x, z, width, depth) = (reader.ReadInt32() / 10.0, reader.ReadInt32() / 10.0, Metres(), Metres());
            var turn = reader.ReadUInt16() * Math.Tau / 65536;
            var (height, roof, use) = (Metres(), Metres(), (BuildingUse)reader.ReadByte());
            buildings.Add(new(x, z, width, depth, turn, height, roof, Enum.IsDefined(use) ? use : BuildingUse.House));
        }
        var trees = new List<Point>();
        for (var left = Count(); left > 0; left--) trees.Add(new(reader.ReadInt32() / 10.0, reader.ReadInt32() / 10.0));
        return new Scenery(minX, minZ, cell, columns, rows, cover, buildings, trees);
    }
}
