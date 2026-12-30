using System.Text.RegularExpressions;
using BitMiracle.LibTiff.Classic;

namespace Weltgleis.Geo;

/// <summary>
/// A folder with tiles of a German 1 m terrain model (DGM1): GeoTIFF tiles of
/// 1000 x 1000 heights in UTM 32N, named after the kilometre of their south-west corner.
/// </summary>
public sealed partial class DemTiles : IElevation
{
    private readonly DemSource _source;
    private const int Size = 1000;
    private const float NoData = -9999;
    private const int KeptTiles = 96; // 4 MB each

    private readonly Dictionary<(int, int), string> _files = [];
    private Dictionary<(int, int), string> _names = [];
    private readonly Dictionary<(int, int), float[]?> _loaded = [];
    private readonly Queue<(int, int)> _order = [];
    public DemSource Source => _source;
    public string Attribution => _source.Attribution;
    public double Spacing => 1;

    /// <summary>GeoTIFF tags that the TIFF library does not know would otherwise be reported for every tile.</summary>
    private sealed class QuietHandler : TiffErrorHandler
    {
        public override void WarningHandler(Tiff tif, string method, string format, params object[] args) { }
        public override void WarningHandlerExt(Tiff tif, object clientData, string method, string format, params object[] args) { }
    }

    static DemTiles() => SilenceWarnings();

    internal static void SilenceWarnings() => Tiff.SetErrorHandler(new QuietHandler());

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

    /// <summary>The tiles that the survey offers. The list is kept for a week.</summary>
    public async Task<IReadOnlySet<(int East, int North)>> ListAsync(Downloader downloader, CancellationToken cancel)
    {
        var index = Path.Combine(Folder, "index.txt");
        var old = index + ".old";
        if (File.Exists(index) && DateTime.UtcNow - File.GetLastWriteTimeUtc(index) > TimeSpan.FromDays(7)) File.Move(index, old, true);
        try
        {
            await downloader.FetchAsync(_source.Index, index, cancel);
        }
        catch (DownloadException) when (File.Exists(old))
        {
            // Without a connection the old list still does.
            File.Move(old, index, true);
        }

        _names = TileName().Matches(await File.ReadAllTextAsync(index, cancel))
            .GroupBy(m => (int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value)))
            .ToDictionary(g => g.Key, g => g.First().Value);
        return _names.Keys.ToHashSet();
    }

    /// <summary>The file name of a tile of the list.</summary>
    public string FileOf((int East, int North) tile) => _names[tile];

    /// <summary>Downloads a tile of the list if it is not there yet.</summary>
    public async Task FetchAsync(Downloader downloader, (int East, int North) tile, CancellationToken cancel)
    {
        if (_files.ContainsKey(tile)) return;
        var target = Path.Combine(Folder, _names[tile]);
        await downloader.FetchAsync(_source.Folder + _names[tile], target, cancel);
        _files[tile] = target;
        _loaded.Remove(tile);
    }

    public static (int, int) TileOf(double east, double north) => ((int)(east / Size), (int)(north / Size));

    /// <summary>The tile with a place in it, by the kilometre of its south-west corner.</summary>
    public static (int East, int North) TileAt(double latitude, double longitude)
    {
        var (east, north) = Utm.FromLatLon(latitude, longitude);
        return TileOf(east, north);
    }

    public double? Height(double latitude, double longitude)
    {
        var (east, north) = Utm.FromLatLon(latitude, longitude);
        return HeightAtUtm(east, north);
    }

    /// <summary>Bilinear height at a UTM position, or null where there is no data.</summary>
    public double? HeightAtUtm(double east, double north)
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
        {
            _loaded[tile] = heights = _files.TryGetValue(tile, out var file) ? Read(file) : null;
            if (heights is not null) _order.Enqueue(tile);
            if (_order.Count > KeptTiles) _loaded.Remove(_order.Dequeue());
        }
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
