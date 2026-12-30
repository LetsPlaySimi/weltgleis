using System.IO.Compression;

namespace Weltgleis.Core.Terrain;

/// <summary>
/// Heights of the landscape on a regular grid, in the local coordinates of a route (x east, z south), in metres
/// above sea level, and which of it is water. Stored gzip-compressed with decimetre precision, see
/// docs/route-format.md.
/// </summary>
public sealed class TerrainGrid
{
    private const string Magic = "WGTG";
    private const short Missing = short.MinValue;

    private readonly short[] _values; // decimetres above Base, row by row from north to south
    private bool[]? _water;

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

    /// <summary>Marks the corners that lie on water.</summary>
    public void MarkWater(Func<double, double, bool> isWater)
    {
        var water = new bool[_values.Length];
        for (var row = 0; row < Rows; row++)
            for (var column = 0; column < Columns; column++)
                water[row * Columns + column] = isWater(MinX + column * Cell, MinZ + row * Cell);
        _water = Array.IndexOf(water, true) >= 0 ? water : null;
    }

    /// <summary>Adds the sea, which is at height zero everywhere. Tides are not taken into account.</summary>
    /// <param name="sea">One value per corner, row by row.</param>
    public void MarkSea(bool[] sea)
    {
        _water ??= new bool[_values.Length];
        var level = (short)Math.Clamp(Math.Round(-Base * 10), short.MinValue + 1, short.MaxValue);
        for (var i = 0; i < sea.Length; i++)
            if (sea[i]) (_water[i], _values[i]) = (true, level);
    }

    public bool HasWater => _water is not null;

    /// <summary>Whether the nearest corner is on water.</summary>
    public bool IsWater(double x, double z)
    {
        if (_water is null) return false;
        var column = (int)Math.Clamp(Math.Round((x - MinX) / Cell), 0, Columns - 1);
        var row = (int)Math.Clamp(Math.Round((z - MinZ) / Cell), 0, Rows - 1);
        return _water[row * Columns + column];
    }

    /// <summary>How much of the surroundings is water, from 0 to 1, changing smoothly across the shore.</summary>
    public double Wetness(double x, double z)
    {
        if (_water is null) return 0;
        var fx = Math.Clamp((x - MinX) / Cell, 0, Columns - 1);
        var fz = Math.Clamp((z - MinZ) / Cell, 0, Rows - 1);
        var (i, j) = (Math.Min((int)fx, Columns - 2), Math.Min((int)fz, Rows - 2));
        var (tx, tz) = (fx - i, fz - j);
        double At(int column, int row) => _water[row * Columns + column] ? 1 : 0;
        return (At(i, j) * (1 - tx) + At(i + 1, j) * tx) * (1 - tz)
            + (At(i, j + 1) * (1 - tx) + At(i + 1, j + 1) * tx) * tz;
    }

    /// <summary>The height of the nearest corner if it is water, otherwise null.</summary>
    public double? WaterLevel(double x, double z)
    {
        if (!IsWater(x, z)) return null;
        var column = (int)Math.Clamp(Math.Round((x - MinX) / Cell), 0, Columns - 1);
        var row = (int)Math.Clamp(Math.Round((z - MinZ) / Cell), 0, Rows - 1);
        return _values[row * Columns + column] is var v && v != Missing ? Base + v / 10.0 : Base;
    }

    /// <summary>
    /// Evens out the water. Terrain models have no ground under water and are noisy along the banks, so each body
    /// of water gets one level per block of 200 m, low enough to ignore what reaches in from the shore. A river
    /// still falls from block to block.
    /// </summary>
    public void LevelWater()
    {
        if (_water is null) return;
        var block = Math.Max(1, (int)Math.Round(200 / Cell));
        var seen = new bool[_values.Length];
        var stack = new Stack<int>();
        for (var start = 0; start < _values.Length; start++)
        {
            if (!_water[start] || seen[start]) continue;
            var body = new List<int>();
            seen[start] = true;
            stack.Push(start);
            while (stack.TryPop(out var i))
            {
                body.Add(i);
                var (column, row) = (i % Columns, i / Columns);
                foreach (var (c, r) in new[] { (column - 1, row), (column + 1, row), (column, row - 1), (column, row + 1) })
                {
                    var next = r * Columns + c;
                    if (c < 0 || r < 0 || c >= Columns || r >= Rows || !_water[next] || seen[next]) continue;
                    seen[next] = true;
                    stack.Push(next);
                }
            }
            foreach (var part in body.GroupBy(i => (i % Columns / block, i / Columns / block)))
            {
                var heights = part.Select(i => _values[i]).Where(v => v != Missing).Order().ToList();
                if (heights.Count == 0) continue;
                var level = heights[heights.Count / 5];
                foreach (var i in part) _values[i] = level;
            }
        }
    }

    /// <summary>
    /// Gives corners without data the height of the nearest corner that has one, so that land continues beyond
    /// the measured strip.
    /// </summary>
    public void FillGaps()
    {
        var queue = new Queue<int>();
        for (var i = 0; i < _values.Length; i++)
            if (_values[i] != Missing) queue.Enqueue(i);
        while (queue.TryDequeue(out var i))
        {
            var (column, row) = (i % Columns, i / Columns);
            foreach (var (c, r) in new[] { (column - 1, row), (column + 1, row), (column, row - 1), (column, row + 1) })
            {
                if (c < 0 || r < 0 || c >= Columns || r >= Rows || _values[r * Columns + c] != Missing) continue;
                _values[r * Columns + c] = _values[i];
                queue.Enqueue(r * Columns + c);
            }
        }
    }

    /// <summary>A copy with hand-made changes, applied one after the other. This grid stays as it is.</summary>
    public TerrainGrid Apply(IReadOnlyList<GroundEdit> edits)
    {
        if (edits.All(e => e.Tool == GroundTool.Cover)) return this;
        var values = (short[])_values.Clone();
        var water = (bool[]?)_water?.Clone();
        // In full precision, because many weak strokes add up.
        var changed = new Dictionary<int, double>();
        double At(int i) => changed.TryGetValue(i, out var height) ? height : _values[i] is var v && v != Missing ? Base + v / 10.0 : Base;
        foreach (var edit in edits)
        {
            if (edit.Tool == GroundTool.Cover) continue;
            // A stroke between the corners of a coarse grid still has to do something.
            var radius = Math.Max(edit.Radius, Cell);
            var (left, right) = (Math.Max(0, (int)Math.Ceiling((edit.At.X - radius - MinX) / Cell)), Math.Min(Columns - 1, (int)Math.Floor((edit.At.X + radius - MinX) / Cell)));
            var (top, bottom) = (Math.Max(0, (int)Math.Ceiling((edit.At.Z - radius - MinZ) / Cell)), Math.Min(Rows - 1, (int)Math.Floor((edit.At.Z + radius - MinZ) / Cell)));
            var stroke = new List<(int, double)>();
            var reach = Math.Clamp((int)Math.Round(radius / 4 / Cell), 1, 6); // corners whose mean smooths
            for (var row = top; row <= bottom; row++)
                for (var column = left; column <= right; column++)
                {
                    var i = row * Columns + column;
                    var distance = new Network.Point(MinX + column * Cell - edit.At.X, MinZ + row * Cell - edit.At.Z).Length;
                    if (distance > radius) continue;
                    if (edit.Tool == GroundTool.Water)
                    {
                        (water ??= new bool[values.Length])[i] = true;
                        stroke.Add((i, edit.Amount));
                        continue;
                    }
                    var (height, strength) = (At(i), LandscapeEdits.Strength(distance, radius));
                    if (strength <= 0) continue;
                    if (edit.Tool == GroundTool.Smooth)
                    {
                        var sum = 0.0;
                        for (var r = row - reach; r <= row + reach; r++)
                            for (var c = column - reach; c <= column + reach; c++)
                                sum += At(Math.Clamp(r, 0, Rows - 1) * Columns + Math.Clamp(c, 0, Columns - 1));
                        stroke.Add((i, height + (sum / ((2 * reach + 1) * (2 * reach + 1)) - height) * strength));
                        continue;
                    }
                    var after = edit.Tool == GroundTool.Raise ? height + edit.Amount * strength : height + (edit.Amount - height) * strength;
                    if (water is not null && after > height + 0.05) water[i] = false;
                    stroke.Add((i, after));
                }
            foreach (var (i, height) in stroke) changed[i] = height;
        }
        foreach (var (i, height) in changed)
            values[i] = (short)Math.Clamp(Math.Round((height - Base) * 10), short.MinValue + 1, short.MaxValue);
        return new TerrainGrid(MinX, MinZ, Cell, Columns, Rows, Base, values) { _water = water };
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
        if (_water is null) return;
        var bits = new byte[(_water.Length + 7) / 8];
        for (var i = 0; i < _water.Length; i++)
            if (_water[i]) bits[i / 8] |= (byte)(1 << (i % 8));
        writer.Write(bits);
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
        var grid = new TerrainGrid(minX, minZ, cell, columns, rows, baseHeight, values);
        var bits = reader.ReadBytes((values.Length + 7) / 8);
        if (bits.Length == 0) return grid;
        if (bits.Length < (values.Length + 7) / 8) throw new InvalidDataException("Terrain grid cut off in the water.");
        grid._water = Enumerable.Range(0, values.Length).Select(i => (bits[i / 8] & (1 << (i % 8))) != 0).ToArray();
        return grid;
    }
}
