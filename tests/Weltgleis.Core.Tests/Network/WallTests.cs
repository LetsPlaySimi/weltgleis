using Weltgleis.Core.Network;
using Weltgleis.Core.Terrain;

namespace Weltgleis.Core.Tests.Network;

public class WallTests
{
    /// <summary>A level track heading east, 300 m long, 50 m above sea level.</summary>
    private static readonly NetworkData Data = new()
    {
        Format = 1,
        Name = "Test",
        Attribution = "none",
        OriginLatitude = 0,
        OriginLongitude = 0,
        From = "A",
        To = "B",
        OriginHeight = 50,
        Stations = [],
        Nodes = [new(1, 0, 0), new(2, 300, 0)],
        Ways = [new() { Id = 1, Nodes = [1, 2], Ground = [50, 50] }],
    };

    private static WallData[] Detect(Func<double, double, double> ground) =>
        WallDetector.Detect(new TrackGraph(Data), (x, z) => ground(x, z));

    [Fact]
    public void FindsAWallWhereTheGroundDropsAtOnce()
    {
        // South of the track (to the right going east) the ground falls 5 m at 8 m from it.
        var wall = Assert.Single(Detect((_, z) => z > 8.5 ? 45 : 50));
        Assert.False(wall.Cut);
        Assert.All(wall.Points, p =>
        {
            Assert.InRange(p[1], 7, 10);
            Assert.Equal(45, p[2], 1);
            Assert.Equal(50 - TerrainShaper.FormationDepth, p[3], 1);
        });
        Assert.InRange(wall.Points.Max(p => p[0]) - wall.Points.Min(p => p[0]), 250, 300);
        // The track is on the left, seen along the points: going east for a wall on the south side.
        Assert.True(wall.Points[^1][0] > wall.Points[0][0]);
    }

    [Fact]
    public void FindsAWallInACutting()
    {
        var wall = Assert.Single(Detect((_, z) => z < -6.5 ? 56 : 50));
        Assert.True(wall.Cut);
        Assert.All(wall.Points, p => Assert.InRange(p[1], -8, -5));
        Assert.Equal(56, wall.Points[10][3], 1);
        Assert.True(wall.Points[^1][0] < wall.Points[0][0]);
    }

    [Fact]
    public void EarthBanksAndUnderpassesAreNotWalls()
    {
        Assert.Empty(Detect((_, z) => 50 - Math.Max(0, Math.Abs(z) - 6) / 1.5));
        // A street under the line: the ground is low right below the track.
        Assert.Empty(Detect((x, _) => x is > 100 and < 120 ? 45 : 50));
    }

    [Fact]
    public void WallsRunUpToAStreetUnderTheLine()
    {
        // Level ground behind walls on the south side, and a street through it between 150 and 170 m.
        var walls = Detect((x, z) => z > 8.5 || x is > 150 and < 170 ? 45 : 50);
        Assert.Equal(2, walls.Length);
        var ends = walls.SelectMany(w => w.Points).Select(p => p[0]).ToList();
        Assert.InRange(ends.Where(x => x < 160).Max(), 145, 153);
        Assert.InRange(ends.Where(x => x > 160).Min(), 167, 175);
    }

    [Fact]
    public void TwoLinesWithAGapBetweenThemHaveWallsOnBothSides()
    {
        // A second track 20 m further south, and street level between the two.
        var two = Data with
        {
            Nodes = [.. Data.Nodes, new(3, 0, 20), new(4, 300, 20)],
            Ways = [.. Data.Ways, new() { Id = 2, Nodes = [3, 4], Ground = [50, 50] }],
        };
        var walls = WallDetector.Detect(new TrackGraph(two), (_, z) => z is > 6.5 and < 13.5 ? 45 : 50);
        Assert.Contains(walls, w => w.Points.All(p => p[1] is > 5 and < 9));
        Assert.Contains(walls, w => w.Points.All(p => p[1] is > 11 and < 15));
    }

    [Fact]
    public void FindsAWallRightAtTheShoulder()
    {
        var wall = Assert.Single(Detect((_, z) => z > 3 ? 45 : 50));
        Assert.All(wall.Points, p => Assert.InRange(p[1], 3.5, 4.5));
    }

    [Fact]
    public void GroundStepsBehindTheWall()
    {
        var walls = Detect((_, z) => z > 8.5 ? 45 : 50);
        var grid = TerrainGrid.Create(-50, -50, 5, 81, 21, 50, (_, z) => z > 8.5 ? 45 : 50);
        var shaper = new TerrainShaper(grid, new TrackGraph(Data with { Walls = walls }));
        var wall = walls[0].Points[10][1];

        Assert.Equal(-TerrainShaper.FormationDepth, shaper.Height(150, wall - 3), 2); // filled up to the wall
        Assert.Equal(-5, shaper.Height(150, wall + 0.5), 2);                           // the street below, no bank
        Assert.Equal(-5, shaper.Height(150, wall + 8), 2);
    }
}
