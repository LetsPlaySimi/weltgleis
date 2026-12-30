using System.Globalization;
using BitMiracle.LibTiff.Classic;

namespace Weltgleis.Geo;

/// <summary>
/// Copernicus GLO-30, a surface model of the whole world with one height per arc second (about 30 m). It includes
/// trees and buildings. One GeoTIFF per degree, named after its south-west corner. The first row lies on the
/// northern edge and the first column on the western edge of the tile; towards the poles tiles have fewer columns.
/// </summary>
public sealed class Glo30Tiles(string folder) : IElevation
{
    private const int Rows = 3600;

    private sealed record Raster(int Width, float[] Heights);

    private readonly Dictionary<(int, int), Raster?> _loaded = [];

    // The wording is prescribed for adapted data by the licence of Copernicus WorldDEM-30.
    public string Attribution => "produced using Copernicus WorldDEM-30 © DLR e.V. 2010-2014 and © Airbus Defence "
        + "and Space GmbH 2014-2018 provided under COPERNICUS by the European Union and ESA; all rights reserved";
    public double Spacing => 30;

    /// <summary>The name of the tile with a place in it, without extension.</summary>
    public static string NameOf(double latitude, double longitude) =>
        Name((int)Math.Floor(latitude), (int)Math.Floor(longitude));

    private static string Name(int south, int west) => string.Create(CultureInfo.InvariantCulture,
        $"Copernicus_DSM_COG_10_{(south < 0 ? 'S' : 'N')}{Math.Abs(south):00}_00_{(west < 0 ? 'W' : 'E')}{Math.Abs(west):000}_00_DEM");

    public double? Height(double latitude, double longitude)
    {
        var y = latitude * Rows;
        var south = (long)Math.Floor(y);
        var (low, high) = (OnRow(south, longitude), OnRow(south + 1, longitude));
        // At the edge of the data one side is better than nothing.
        return low is { } a && high is { } b ? a + (b - a) * (y - south) : low ?? high;
    }

    /// <summary>Height on a line of latitude, counted in arc seconds, between the two nearest columns.</summary>
    private double? OnRow(long row, double longitude)
    {
        var tileSouth = (int)Math.Ceiling(row / (double)Rows) - 1;
        var line = (int)((tileSouth + 1L) * Rows - row);
        var tileWest = (int)Math.Floor(longitude);
        if (Tile(tileSouth, tileWest) is not { } tile) return null;
        var x = (longitude - tileWest) * tile.Width;
        var column = Math.Min((int)x, tile.Width - 1);
        var left = tile.Heights[line * tile.Width + column];
        var right = column + 1 < tile.Width
            ? tile.Heights[line * tile.Width + column + 1]
            : Tile(tileSouth, tileWest + 1 == 180 ? -180 : tileWest + 1) is { } next ? next.Heights[line * next.Width] : left;
        return left + (right - left) * (x - column);
    }

    private Raster? Tile(int south, int west)
    {
        if (_loaded.TryGetValue((south, west), out var known)) return known;
        var file = Path.Combine(folder, Name(south, west) + ".tif");
        return _loaded[(south, west)] = File.Exists(file) ? Read(file) : null;
    }

    private static Raster Read(string file)
    {
        DemTiles.SilenceWarnings();
        using var tiff = Tiff.Open(file, "r") ?? throw new InvalidDataException($"Cannot read {file}.");
        var width = tiff.GetField(TiffTag.IMAGEWIDTH)[0].ToInt();
        var height = tiff.GetField(TiffTag.IMAGELENGTH)[0].ToInt();
        if (height != Rows || width is < 1 or > Rows || tiff.GetField(TiffTag.BITSPERSAMPLE)[0].ToInt() != 32 || !tiff.IsTiled())
            throw new InvalidDataException($"{file}: expected a tiled raster of {Rows} rows of 32 bit floats.");
        var (tileWidth, tileHeight) = (tiff.GetField(TiffTag.TILEWIDTH)[0].ToInt(), tiff.GetField(TiffTag.TILELENGTH)[0].ToInt());
        var heights = new float[width * height];
        var buffer = new byte[tiff.TileSize()];
        for (var y = 0; y < height; y += tileHeight)
            for (var x = 0; x < width; x += tileWidth)
            {
                if (tiff.ReadTile(buffer, 0, x, y, 0, 0) < 0) throw new InvalidDataException($"{file}: broken at {x}, {y}.");
                for (var row = 0; row < Math.Min(tileHeight, height - y); row++)
                    Buffer.BlockCopy(buffer, row * tileWidth * sizeof(float), heights,
                        ((y + row) * width + x) * sizeof(float), Math.Min(tileWidth, width - x) * sizeof(float));
            }
        return new Raster(width, heights);
    }
}
