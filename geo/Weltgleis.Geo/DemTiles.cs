using System.Text.RegularExpressions;
using BitMiracle.LibTiff.Classic;

namespace Weltgleis.Geo;

/// <summary>
/// A folder with tiles of a German 1 m terrain model (DGM1): GeoTIFF tiles of
/// 1000 x 1000 heights in UTM 32N, named after the kilometre of their south-west corner.
/// </summary>
public sealed partial class DemTiles
{
    private readonly DemSource _source;
    private const int Size = 1000;
    private const float NoData = -9999;

    private readonly Dictionary<(int, int), string> _files = [];
    private readonly Dictionary<(int, int), float[]?> _loaded = [];
    public DemSource Source => _source;

    /// <summary>GeoTIFF tags that the TIFF library does not know would otherwise be reported for every tile.</summary>
    private sealed class QuietHandler : TiffErrorHandler
    {
        public override void WarningHandler(Tiff tif, string method, string format, params object[] args) { }
        public override void WarningHandlerExt(Tiff tif, object clientData, string method, string format, params object[] args) { }
    }

    static DemTiles() => Tiff.SetErrorHandler(new QuietHandler());

    public DemTiles(string folder, DemSource? source = null)
    {
        _source = source ?? DemSource.NorthRhineWestphalia;
        Folder = folder;
        Directory.CreateDirectory(folder);
        foreach (var file in Directory.GetFiles(folder, "*.tif"))
            if (TileName().Match(Path.GetFileName(file)) is { Success: true } m)
                _files[(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value))] = file;
    }

    public string Folder { get; }

    /// <summary>Downloads the tiles that are needed and not there yet. Returns how many were fetched.</summary>
    public async Task<int> DownloadAsync(IEnumerable<(int East, int North)> tiles, Action<string> log)
    {
        var missing = tiles.Distinct().Where(t => !_files.ContainsKey(t)).ToList();
        if (missing.Count == 0) return 0;
        using var http = new HttpClient();
        http.DefaultRequestHeaders.UserAgent.ParseAdd("weltgleis-import");
        var index = await http.GetStringAsync(_source.Index);
        var names = TileName().Matches(index)
            .DistinctBy(m => (m.Groups[1].Value, m.Groups[2].Value))
            .ToDictionary(m => (int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value)), m => m.Value);

        var fetched = 0;
        foreach (var tile in missing)
        {
            if (!names.TryGetValue(tile, out var name))
            {
                log($"No height tile for {tile.East}/{tile.North} from this source.");
                continue;
            }
            var target = Path.Combine(Folder, name);
            await File.WriteAllBytesAsync(target + ".part", await http.GetByteArrayAsync(_source.Folder + name));
            File.Move(target + ".part", target, overwrite: true);
            _files[tile] = target;
            fetched++;
            log($"Downloaded {name}");
        }
        return fetched;
    }

    public static (int, int) TileOf(double east, double north) => ((int)(east / Size), (int)(north / Size));

    /// <summary>Bilinear height at a UTM position, or null where there is no data.</summary>
    public double? Height(double east, double north)
    {
        // Heights belong to the middle of each square metre.
        var (x, y) = (east - 0.5, north - 0.5);
        var (i, j) = ((int)Math.Floor(x), (int)Math.Floor(y));
        var (tx, ty) = (x - i, y - j);
        if (Cell(i, j) is not { } a || Cell(i + 1, j) is not { } b || Cell(i, j + 1) is not { } c
            || Cell(i + 1, j + 1) is not { } d) return null;
        return (a * (1 - tx) + b * tx) * (1 - ty) + (c * (1 - tx) + d * tx) * ty;
    }

    private float? Cell(int east, int north)
    {
        var tile = (east / Size, north / Size);
        if (!_loaded.TryGetValue(tile, out var heights))
            _loaded[tile] = heights = _files.TryGetValue(tile, out var file) ? Read(file) : null;
        if (heights is null) return null;
        // Rows run from north to south.
        var value = heights[(Size - 1 - north % Size) * Size + east % Size];
        return value == NoData ? null : value;
    }

    private static float[] Read(string file)
    {
        using var tiff = Tiff.Open(file, "r") ?? throw new InvalidDataException($"Cannot read {file}.");
        var width = tiff.GetField(TiffTag.IMAGEWIDTH)[0].ToInt();
        var height = tiff.GetField(TiffTag.IMAGELENGTH)[0].ToInt();
        var bits = tiff.GetField(TiffTag.BITSPERSAMPLE)[0].ToInt();
        if (width != Size || height != Size || bits != 32 || tiff.IsTiled())
            throw new InvalidDataException($"{file}: expected a striped 1000 x 1000 tile of 32 bit floats.");

        var result = new float[Size * Size];
        var line = new byte[tiff.ScanlineSize()];
        for (var row = 0; row < Size; row++)
        {
            if (!tiff.ReadScanline(line, row)) throw new InvalidDataException($"{file}: broken at row {row}.");
            Buffer.BlockCopy(line, 0, result, row * Size * sizeof(float), Size * sizeof(float));
        }
        return result;
    }

    [GeneratedRegex(@"dgm1_32_(\d+)_(\d+)_1_(?:nw|rp)_\d+\.tif")]
    private static partial Regex TileName();
}
