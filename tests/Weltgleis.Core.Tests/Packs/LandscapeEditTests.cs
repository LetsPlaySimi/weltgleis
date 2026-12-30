using Weltgleis.Core.Network;
using Weltgleis.Core.Terrain;

namespace Weltgleis.Core.Tests.Packs;

public class LandscapeEditTests
{
    private static TerrainGrid Flat() => TerrainGrid.Create(-100, -100, 5, 41, 41, 0, (_, _) => 50);

    [Fact]
    public void RaisesTheGroundInTheMiddleAndLeavesTheRest()
    {
        var flat = Flat();
        var hill = flat.Apply([new(GroundTool.Raise, new(0, 0), 40, 6)]);
        Assert.Equal(56, hill.Height(0, 0), 1);
        Assert.Equal(56, hill.Height(15, 0), 1);
        Assert.InRange(hill.Height(30, 0), 50.5, 55.5);
        Assert.Equal(50, hill.Height(45, 0), 1);
        Assert.Equal(50, flat.Height(0, 0), 1);
    }

    [Fact]
    public void ManyWeakStrokesAddUp()
    {
        // Each one is far below the decimetre that the grid stores.
        var strokes = Enumerable.Repeat(new GroundEdit(GroundTool.Raise, new(0, 0), 40, 0.02), 100).ToList();
        Assert.Equal(52, Flat().Apply(strokes).Height(0, 0), 1);
    }

    [Fact]
    public void LevelsAndSmoothsWhatWasRaisedBefore()
    {
        var spike = new GroundEdit(GroundTool.Raise, new(0, 0), 10, 10);
        Assert.Equal(53, Flat().Apply([spike, new(GroundTool.Level, new(0, 0), 60, 53)]).Height(20, 0), 1);
        Assert.InRange(Flat().Apply([spike, new(GroundTool.Smooth, new(0, 0), 60, 0)]).Height(0, 0), 51, 58);
    }

    [Fact]
    public void WaterCanBeMadeAndFilledIn()
    {
        var pond = new GroundEdit(GroundTool.Water, new(0, 0), 20, 49);
        var wet = Flat().Apply([pond]);
        Assert.Equal(49, wet.WaterLevel(0, 0));
        Assert.Null(wet.WaterLevel(40, 0));
        Assert.Null(wet.Apply([new(GroundTool.Raise, new(0, 0), 60, 2)]).WaterLevel(0, 0));
    }

    [Fact]
    public void ClearingsTakeAwayWhatIsInside()
    {
        var cover = Enumerable.Repeat(LandCover.BroadleafForest, 400).ToArray();
        var scenery = new Scenery(-100, -100, 10, 20, 20, cover, [new(0, 0, 10, 10, 0, 5, 3, BuildingUse.House), new(50, 0, 10, 10, 0, 5, 3, BuildingUse.House)], [])
        {
            Roads = [new([new(-90, 0), new(90, 0)], 5, RoadSurface.Asphalt, false), new([new(-90, 60), new(90, 60)], 5, RoadSurface.Asphalt, false)],
        };
        var edited = scenery.Apply([new(GroundTool.Cover, new(60, 60), 20, 0, LandCover.Sand)],
            [new(ClearKind.Buildings, new(0, 0), 5), new(ClearKind.Roads, new(0, 0), 20), new(ClearKind.Trees, new(-50, -50), 30)], [], []);
        Assert.Equal(50, Assert.Single(edited.Buildings).X);
        // The first road falls into two parts, the second is untouched.
        Assert.Equal(3, edited.Roads.Count);
        Assert.All(edited.Roads.SelectMany(r => r.Course), p => Assert.True(p.Length > 20));
        Assert.Equal(LandCover.Sand, edited.CoverAt(60, 60));
        Assert.Equal(LandCover.BroadleafForest, edited.CoverAt(0, 0));
        Assert.Equal(LandCover.BroadleafForest, scenery.CoverAt(60, 60));

        var planting = new Planting(edited, Track(0, 95));
        var plants = planting.Plants(-100, -100, 200).ToList();
        Assert.NotEmpty(plants);
        Assert.All(plants, p => Assert.True((new Point(p.X, p.Z) - new Point(-50, -50)).Length >= 30));
    }

    /// <summary>A straight track from west to east.</summary>
    private static TrackGraph Track(double height, double z, params NodeData[] more) => new(new NetworkData
    {
        Format = 1,
        Name = "",
        Attribution = "",
        OriginLatitude = 51,
        OriginLongitude = 6,
        From = "",
        To = "",
        Nodes = [new(1, -1000, z), new(2, 1000, z), .. more],
        Ways = [new() { Id = 1, Nodes = [1, 2], Ground = [height, height] }],
        Stations = [],
    });

    [Fact]
    public void HeightsReferToTheNearestRailsOrToTheGround()
    {
        var track = Track(60, 0);
        var heights = new HeightReference(new TerrainShaper(TerrainGrid.Create(-300, -300, 5, 121, 121, 0, (_, _) => 50), track), track);
        Assert.Equal(track.Height(0), heights.Rails(new(0, 30)), 2);
        Assert.Equal(50, heights.Rails(new(0, 100)), 1);
        Assert.Equal(50, heights.Ground(new(0, 100)), 1);
        Assert.Null(heights.NearestTrack(new(0, 100)));
        Assert.Equal(30, heights.NearestTrack(new(0, 30))!.Value.Distance, 1);
    }

    [Fact]
    public void LinesFollowTheTrackBesideThem()
    {
        var line = TrackFollower.Beside(Track(0, 0), new(-200, 5), new(200, 9))!;
        Assert.InRange(line[0].X, -205, -195);
        Assert.InRange(line[^1].X, 195, 205);
        Assert.Equal(5, line[0].Z, 1);
        Assert.Equal(9, line[^1].Z, 1);
        Assert.All(TrackFollower.Beside(Track(0, 0), new(200, -5), new(-200, -5), 3.7)!, p => Assert.Equal(-3.7, p.Z, 1));
        Assert.Null(TrackFollower.Beside(Track(0, 0), new(-200, 80), new(200, 80)));
    }
}
