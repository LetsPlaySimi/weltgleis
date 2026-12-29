using Weltgleis.Core.Network;
using Weltgleis.Core.Terrain;

namespace Weltgleis.Core.Tests.Network;

public class TunnelTests
{
    /// <summary>A level track heading east that passes through a 30 m high hill between 200 and 400 m.</summary>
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
        Nodes = [new(1, 0, 0), new(2, 200, 0), new(3, 400, 0), new(4, 600, 0)],
        Ways =
        [
            new() { Id = 1, Nodes = [1, 2], Electrified = true, Ground = [50, 50] },
            new() { Id = 2, Nodes = [2, 3], Electrified = true, Tunnel = true, Ground = [80, 80] },
            new() { Id = 3, Nodes = [3, 4], Electrified = true, Ground = [50, 50] },
        ],
    };

    private static double Hill(double x, double z) => x is > 200 and < 400 ? 80 : 50;

    [Fact]
    public void TheHillStaysAboveTheTunnelAndTheMouthIsOpen()
    {
        var shaper = new TerrainShaper(TerrainGrid.Create(-20, -100, 5, 129, 41, 50, (x, z) => Hill(x, z)), new TrackGraph(Data));
        Assert.True(shaper.HasTunnels);
        Assert.Equal(30, shaper.Height(300, 0), 1);
        Assert.False(shaper.InTunnelMouth(300, 0, 30));  // the hill above
        Assert.True(shaper.InTunnelMouth(203, 0, 2));    // ground that would block the entrance
        Assert.False(shaper.InTunnelMouth(203, 8, 2));   // beside it
    }

    [Fact]
    public void ThereAreNoMastsInATunnel()
    {
        var layout = Catenary.Build(new TrackGraph(Data));
        Assert.DoesNotContain(layout.Masts, m => m.From.X is > 205 and < 395);
        Assert.Contains(layout.Wires, w => w.From.X is > 280 and < 320);
    }

    [Fact]
    public void GroundUnderWaterIsTheBed()
    {
        var grid = TerrainGrid.Create(-20, -100, 5, 129, 41, 50, (_, _) => 40);
        grid.MarkWater((_, z) => z > 20);
        var shaper = new TerrainShaper(grid, new TrackGraph(Data));
        Assert.Equal(-10, shaper.WaterLevel(100, 60)!.Value, 1);
        Assert.Equal(-11.5, shaper.Height(100, 60), 1);
        Assert.Null(shaper.WaterLevel(100, -60));
    }

    [Fact]
    public void EarthCoversATunnelWhereTheHillIsTooThin()
    {
        var shaper = new TerrainShaper(TerrainGrid.Create(-20, -100, 5, 129, 41, 50, (_, _) => 50), new TrackGraph(Data));
        Assert.Equal(8, shaper.Height(300, 0), 1);
        Assert.Equal(8, shaper.Height(205, 0), 1);
        Assert.Equal(-TerrainShaper.FormationDepth, shaper.Height(195, 0), 1); // nothing in front of the portal
        Assert.Equal(0, shaper.Height(300, 40), 1);
        Assert.False(shaper.InTunnelMouth(199, 0, -0.65));                      // the ground under the track stays
    }

    [Fact]
    public void GroundCrossingAPortalIsLeftOutButNotTheGroundUnderTheTrack()
    {
        var shaper = new TerrainShaper(TerrainGrid.Create(-20, -100, 5, 129, 41, 50, (_, _) => 50), new TrackGraph(Data));
        Assert.True(shaper.BlocksTunnel((197.5, -1, -0.65), (200.5, -1, 8), (197.5, 1.5, -0.65)));
        Assert.False(shaper.BlocksTunnel((195, -1, -0.65), (197.5, -1, -0.65), (195, 1.5, -0.65)));
        Assert.True(shaper.TunnelNear(100, -100, 200));
        Assert.False(shaper.TunnelNear(1000, 1000, 200));
    }

    [Fact]
    public void ASingleTrackHasItsOwnBoreAndAPortalAtEachEnd()
    {
        var layout = Tunnels.Build(new TrackGraph(Data));
        Assert.Equal([200.0, 400.0], layout.Portals.Select(p => Math.Round(p.Mouth.At.X, 3)).Order().ToArray());
        Assert.All(layout.Pieces, p => Assert.True(p.A.SharedRight is null && p.A.SharedLeft is null));
    }

    [Fact]
    public void TwoTracksFourMetresApartShareOneBore()
    {
        var data = Data with
        {
            Nodes = [.. Data.Nodes, new(5, 0, 4), new(6, 200, 4), new(7, 400, 4), new(8, 600, 4)],
            Ways =
            [
                .. Data.Ways,
                new() { Id = 4, Nodes = [5, 6], Ground = [50, 50] },
                new() { Id = 5, Nodes = [6, 7], Tunnel = true, Ground = [80, 80] },
                new() { Id = 6, Nodes = [7, 8], Ground = [50, 50] },
            ],
        };
        var pieces = Tunnels.Build(new TrackGraph(data)).Pieces;
        Assert.NotEmpty(pieces);
        foreach (var piece in pieces)
        {
            // Heading east, south (+z) is on the right.
            var end = piece.A;
            var northern = end.At.Z < 2;
            var towards = (end.Right.Z > 0) == northern ? end.SharedRight : end.SharedLeft;
            var away = (end.Right.Z > 0) == northern ? end.SharedLeft : end.SharedRight;
            Assert.Equal(2, towards!.Value, 1);
            Assert.Null(away);
        }
    }

    [Fact]
    public void WaterIsLevelDespiteNoiseAtTheBanks()
    {
        var grid = TerrainGrid.Create(0, 0, 10, 20, 20, 0, (x, z) => x == 100 && z == 100 ? 90 : 12);
        grid.MarkWater((_, _) => true);
        grid.LevelWater();
        Assert.Equal(12, grid.WaterLevel(100, 100)!.Value, 1);
    }
}
