using System.IO.Compression;

namespace Weltgleis.Core.Terrain;

/// <summary>
/// Heights of the landscape on a regular grid, in the local coordinates of a route (x east, z south), in metres
/// above sea level. Stored gzip-compressed with decimetre precision, see docs/route-format.md.
/// </summary>
public sealed class TerrainGrid
{
    private const string Magic = "WGTG";
    private const short Missing = short.MinValue;

    private readonly short[] _values; // decimetres above Base, row by row from north to south

    private TerrainGrid(double minX, double minZ, double cell, int columns, int rows, float baseHeight, short[] values)
    {
        (MinX, MinZ, Cell, Columns, Rows, Base, _values) = (minX, minZ, cell, columns, rows, baseHeight, values);
    }

    public double MinX { get; }
    public double MinZ { get; }
    public double Cell { get; }
    public int Columns { get; }
    public int Rows { get; }
    public float Base { get; }
    public double MaxX => MinX + (Columns - 1) * Cell;
    public double MaxZ => MinZ + (Rows - 1) * Cell;

    /// <summary>Builds a grid by asking for the height at every corner; null means no data.</summary>
    public static TerrainGrid Create(double minX, double minZ, double cell, int columns, int rows,
        float baseHeight, Func<double, double, double?> height)
    {
        var values = new short[columns * rows];
        for (var row = 0; row < rows; row++)
            for (var column = 0; column < columns; column++)
                values[row * columns + column] = height(minX + column * cell, minZ + row * cell) is { } h
                    ? (short)Math.Clamp(Math.Round((h - baseHeight) * 10), short.MinValue + 1, short.MaxValue)
                    : Missing;
        return new TerrainGrid(minX, minZ, cell, columns, rows, baseHeight, values);
    }

    /// <summary>Bilinear height. Outside the grid the edge continues; where there is no data it is Base.</summary>
    public double Height(double x, double z)
    {
        var fx = Math.Clamp((x - MinX) / Cell, 0, Columns - 1);
        var fz = Math.Clamp((z - MinZ) / Cell, 0, Rows - 1);
        var (i, j) = (Math.Min((int)fx, Columns - 2), Math.Min((int)fz, Rows - 2));
        var (tx, tz) = (fx - i, fz - j);
        double At(int column, int row) =>
            _values[row * Columns + column] is var v && v != Missing ? Base + v / 10.0 : Base;
        return (At(i, j) * (1 - tx) + At(i + 1, j) * tx) * (1 - tz)
            + (At(i, j + 1) * (1 - tx) + At(i + 1, j + 1) * tx) * tz;
    }

    public void Write(Stream stream)
    {
        using var zip = new GZipStream(stream, CompressionLevel.SmallestSize, leaveOpen: true);
        using var writer = new BinaryWriter(zip);
        writer.Write(Magic.ToCharArray());
        writer.Write(MinX);
        writer.Write(MinZ);
        writer.Write(Cell);
        writer.Write(Columns);
        writer.Write(Rows);
        writer.Write(Base);
        // Differences to the left neighbour compress far better than the heights themselves.
        var previous = (short)0;
        foreach (var value in _values)
        {
            writer.Write(unchecked((short)(value - previous)));
            previous = value;
        }
    }

    public static TerrainGrid Read(Stream stream)
    {
        using var zip = new GZipStream(stream, CompressionMode.Decompress, leaveOpen: true);
        using var reader = new BinaryReader(zip);
        if (new string(reader.ReadChars(4)) != Magic) throw new InvalidDataException("Not a terrain grid.");
        var (minX, minZ, cell) = (reader.ReadDouble(), reader.ReadDouble(), reader.ReadDouble());
        var (columns, rows, baseHeight) = (reader.ReadInt32(), reader.ReadInt32(), reader.ReadSingle());
        if (columns < 2 || rows < 2 || (long)columns * rows > 100_000_000 || cell <= 0)
            throw new InvalidDataException("Terrain grid with impossible size.");
        var values = new short[columns * rows];
        var previous = (short)0;
        for (var i = 0; i < values.Length; i++) values[i] = previous = unchecked((short)(previous + reader.ReadInt16()));
        return new TerrainGrid(minX, minZ, cell, columns, rows, baseHeight, values);
    }
}
