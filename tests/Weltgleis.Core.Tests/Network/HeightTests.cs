using BitMiracle.LibTiff.Classic;
using Weltgleis.Core.Terrain;
using Weltgleis.Geo;

namespace Weltgleis.Core.Tests.Network;

public class HeightTests
{
    // Reference values from GDAL's gdaltransform, EPSG:4326 to EPSG:25832.
    [Theory]
    [InlineData(51.1965686, 6.4462078, 321572.307, 5674784.195)]
    [InlineData(51.1964223, 6.4460409, 321560.083, 5674768.334)]
    public void UtmMatchesGdal(double latitude, double longitude, double east, double north)
    {
        var (e, n) = Utm.FromLatLon(latitude, longitude);
        Assert.Equal(east, e, tolerance: 0.01);
        Assert.Equal(north, n, tolerance: 0.01);
    }

    [Fact]
    public void ReadsAHeightTileAndInterpolates()
    {
        var folder = Directory.CreateTempSubdirectory("weltgleis-dem").FullName;
        try
        {
            // A plane rising 1 cm per metre to the east and 2 cm per metre to the north.
            using (var tiff = Tiff.Open(Path.Combine(folder, "dgm1_32_320_5670_1_nw_2022.tif"), "w"))
            {
                tiff.SetField(TiffTag.IMAGEWIDTH, 1000);
                tiff.SetField(TiffTag.IMAGELENGTH, 1000);
                tiff.SetField(TiffTag.BITSPERSAMPLE, 32);
                tiff.SetField(TiffTag.SAMPLESPERPIXEL, 1);
                tiff.SetField(TiffTag.SAMPLEFORMAT, SampleFormat.IEEEFP);
                tiff.SetField(TiffTag.COMPRESSION, Compression.LZW);
                tiff.SetField(TiffTag.PLANARCONFIG, PlanarConfig.CONTIG);
                tiff.SetField(TiffTag.ROWSPERSTRIP, 2);
                var line = new byte[4000];
                for (var row = 0; row < 1000; row++)
                {
                    var values = Enumerable.Range(0, 1000).Select(c => (float)(10 + 0.01 * (c + 0.5) + 0.02 * (999.5 - row))).ToArray();
                    Buffer.BlockCopy(values, 0, line, 0, 4000);
                    tiff.WriteScanline(line, row);
                }
            }

            var tiles = new DemTiles(folder);
            Assert.Equal(10 + 2.5 + 8, tiles.HeightAtUtm(320_250, 5_670_400)!.Value, 3);
            Assert.Null(tiles.HeightAtUtm(319_000, 5_670_400));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void TerrainGridSurvivesARoundTrip()
    {
        var grid = TerrainGrid.Create(-10, -20, 5, 5, 9, 40, (x, z) => x > 9 ? null : 40 + x * 0.1 - z * 0.2);
        var stream = new MemoryStream();
        grid.Write(stream);
        stream.Position = 0;
        var copy = TerrainGrid.Read(stream);
        Assert.Equal(40 + 0.25 + 1.5, copy.Height(2.5, -7.5), 1);
        Assert.Equal(40, copy.Height(10, 0), 3); // no data
    }
}
