using Weltgleis.Core.Terrain;
using Weltgleis.Geo;

namespace Weltgleis.Core.Tests.Network;

public class WaterTests
{
    // A square lake of about 220 m with a square island in it, around latitude and longitude zero.
    private const string Lake = """
        {"elements":[{"type":"relation","id":1,"members":[
          {"type":"way","role":"outer","geometry":[{"lat":0.001,"lon":-0.001},{"lat":0.001,"lon":0.001},{"lat":-0.001,"lon":0.001}]},
          {"type":"way","role":"outer","geometry":[{"lat":-0.001,"lon":0.001},{"lat":-0.001,"lon":-0.001},{"lat":0.001,"lon":-0.001}]},
          {"type":"way","role":"inner","geometry":[{"lat":0.0002,"lon":-0.0002},{"lat":0.0002,"lon":0.0002},{"lat":-0.0002,"lon":0.0002},{"lat":-0.0002,"lon":-0.0002},{"lat":0.0002,"lon":-0.0002}]}
        ]}]}
        """;

    [Fact]
    public void MarksTheLakeButNotItsIslandOrTheShore()
    {
        var wet = WaterAreas.FromOverpass(Lake, 0, 0).Rasterize(-200, -200, 10, 41, 41);
        bool At(double x, double z) => wet[(int)((z + 200) / 10) * 41 + (int)((x + 200) / 10)];
        Assert.True(At(70, 0));
        Assert.True(At(-70, 70));
        Assert.False(At(0, 0));
        Assert.False(At(150, 0));
        Assert.False(At(0, -150));
    }

    [Fact]
    public void GridKeepsWaterAndFillsGaps()
    {
        var grid = TerrainGrid.Create(0, 0, 10, 5, 4, 100, (x, _) => x <= 20 ? 100 + x : null);
        grid.FillGaps();
        grid.MarkWater((x, z) => x == 0 && z == 0);
        var stream = new MemoryStream();
        grid.Write(stream);
        stream.Position = 0;
        var copy = TerrainGrid.Read(stream);
        Assert.Equal(120, copy.Height(40, 0), 3);
        Assert.True(copy.IsWater(2, 3));
        Assert.False(copy.IsWater(20, 0));
    }
}
