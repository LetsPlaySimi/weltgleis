using Weltgleis.Core.Terrain;
using Weltgleis.Geo;

namespace Weltgleis.Core.Tests.Network;

public class WaterTests
{
    // A square lake of about 220 m with a square island in it, around latitude and longitude zero.
    private const string Lake = """
        {"elements":[{"type":"relation","id":1,"tags":{"natural":"water"},"members":[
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
    public void TheSeaIsOnTheRightOfTheCoastline()
    {
        // A causeway from the west, 60 m wide, that ends at x = 100: its shore runs with the land on the left. The
        // map is only complete between -300 and 300 m; further out the shore is missing.
        const string shore = """
            {"elements":[{"type":"way","id":1,"tags":{"natural":"coastline"},"geometry":[
              {"lat":-0.00027,"lon":-0.0029},{"lat":-0.00027,"lon":0.0009},{"lat":0.00027,"lon":0.0009},{"lat":0.00027,"lon":-0.0029}]}]}
            """;
        var sea = WaterAreas.FromOverpass(shore, 0, 0).Sea!.Rasterize(-600, -600, 10, 121, 121,
            (column, row) => Math.Abs(column - 60) <= 30 && Math.Abs(row - 60) <= 30)!;
        bool At(double x, double z) => sea[(int)((z + 600) / 10) * 121 + (int)((x + 600) / 10)];
        Assert.False(At(0, 0));
        Assert.False(At(-300, 20));
        Assert.True(At(0, 40));
        Assert.True(At(0, -40));
        Assert.True(At(150, 0));
        Assert.True(At(-250, 290));
        // Beyond the known part it goes on as at its edge, for the causeway and for the sea.
        Assert.False(At(-590, 0));
        Assert.True(At(590, 0));
        Assert.True(At(0, -590));

        var grid = TerrainGrid.Create(-600, -600, 10, 121, 121, 5, (_, _) => 3);
        grid.MarkSea(sea);
        Assert.Equal(0, grid.WaterLevel(150, 0));
        Assert.Null(grid.WaterLevel(0, 0));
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
