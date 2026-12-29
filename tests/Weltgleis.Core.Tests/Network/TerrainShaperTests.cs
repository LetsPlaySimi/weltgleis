using Weltgleis.Core.Network;
using Weltgleis.Core.Terrain;

namespace Weltgleis.Core.Tests.Network;

public class TerrainShaperTests
{
    /// <summary>A straight track heading east over level ground, the given height above or below it.</summary>
    private static TerrainShaper Track(double above, bool bridge = false)
    {
        var data = new NetworkData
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
            Nodes = [new(1, 0, 0), new(2, 200, 0)],
            Ways = [new() { Id = 1, Nodes = [1, 2], Ground = [50 + above, 50 + above] }],
        };
        var graph = new TrackGraph(data);
        // The profile ignores the ground on bridges, so the bridge flag is only set for the shaper.
        if (bridge)
            graph = new TrackGraph(data with
            {
                Nodes = [new(1, -100, 0), new(2, 0, 0), new(3, 200, 0), new(4, 300, 0)],
                Ways =
                [
                    new() { Id = 2, Nodes = [1, 2], Ground = [50 + above, 50 + above] },
                    new() { Id = 1, Nodes = [2, 3], Bridge = true },
                    new() { Id = 3, Nodes = [3, 4], Ground = [50 + above, 50 + above] },
                ],
            });
        return new TerrainShaper(TerrainGrid.Create(-200, -100, 10, 61, 21, 50, (_, _) => 50), graph);
    }

    [Theory]
    [InlineData(5, 0, 4.35)]     // crest of the embankment
    [InlineData(5, 6, 4.35)]
    [InlineData(5, 9.5, 2.35)]   // 3 m further out, 2 m down
    [InlineData(5, 30, 0)]       // untouched ground
    [InlineData(-8, 0, -8.65)]   // bottom of the cutting
    [InlineData(-8, 9.5, -6.65)]
    [InlineData(-8, 30, 0)]
    public void ShapesEmbankmentsAndCuttings(double above, double beside, double expected) =>
        Assert.Equal(expected, Track(above).Height(100, beside), tolerance: 0.05);

    [Fact]
    public void GroundStaysUnderABridge()
    {
        var shaper = Track(5, bridge: true);
        Assert.Equal(0, shaper.Height(100, 0), tolerance: 0.05);
        Assert.Equal(0, shaper.Height(3, 0), tolerance: 0.05);      // right behind the abutment
        Assert.Equal(4.35, shaper.Height(-50, 0), tolerance: 0.1);  // the embankment before it
    }

    [Fact]
    public void GridAndSinglePlacesAgree()
    {
        var shaper = Track(5);
        var grid = shaper.Heights(90, -20, 2.5, 9, 17);
        Assert.Equal(shaper.Height(100, -10), grid[4 * 9 + 4], tolerance: 0.001);
    }
}
