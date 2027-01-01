using Weltgleis.Core.Network;
using Weltgleis.Core.Terrain;
using Weltgleis.Geo;

namespace Weltgleis.Core.Tests.Network;

public class SceneryTests
{
    private const double Degree = 111_194.93; // m, with the earth radius of the projection

    /// <summary>A straight track from west to east through the origin, 1 km long.</summary>
    private static NetworkData Line(bool tunnel = false) => new()
    {
        Format = NetworkData.CurrentFormat,
        Name = "Test",
        Attribution = "",
        OriginLatitude = 0,
        OriginLongitude = 0,
        From = "A",
        To = "B",
        Nodes = [new(1, -500, 0), new(2, 500, 0)],
        Ways = [new() { Id = 1, Nodes = [1, 2], Tunnel = tunnel }],
        Stations = [new(1, "A", -400, 0), new(2, "B", 400, 0)],
    };

    private static Scenery Covered(LandCover cover, Building[]? buildings = null, Point[]? trees = null) =>
        new(-500, -500, 10, 100, 100, Enumerable.Repeat(cover, 10_000).ToArray(), buildings ?? [], trees ?? []);

    private static readonly TerrainGrid Flat = TerrainGrid.Create(-500, -500, 10, 101, 101, 0, (_, _) => 0);

    private static string Ring(double west, double north, double east, double south)
    {
        string At(double x, double z) => FormattableString.Invariant($"{{\"lat\":{-z / Degree:0.00000000},\"lon\":{x / Degree:0.00000000}}}");
        return $"[{At(west, north)},{At(east, north)},{At(east, south)},{At(west, south)},{At(west, north)}]";
    }

    private static string Way(int id, string tags, double west, double north, double east, double south) =>
        $"{{\"type\":\"way\",\"id\":{id},\"tags\":{{{tags}}},\"geometry\":{Ring(west, north, east, south)}}}";

    private static Scenery Read(params string[] elements)
    {
        var land = new LandReader(0, 0);
        var answer = $"{{\"elements\":[{string.Join(',', elements)}]}}";
        land.Add(answer);
        land.Add(answer); // neighbouring sections overlap
        return land.Build(Line(), Flat);
    }

    [Fact]
    public void SurvivesTheFile()
    {
        var house = new Building(12.3, -45.6, 12, 8.5, 1.2, 6, 3.4, BuildingUse.Church);
        using var file = new MemoryStream();
        Covered(LandCover.Vineyard, [house], [new(-7.5, 8.1)]).Write(file);
        file.Position = 0;
        var copy = Scenery.Read(file);
        Assert.Equal(LandCover.Vineyard, copy.CoverAt(499, -499));
        Assert.Equal(LandCover.Unknown, copy.CoverAt(501, 0));
        var read = Assert.Single(copy.Buildings);
        Assert.Equal(house.Turn, read.Turn, 3);
        Assert.Equal(house, read with { Turn = house.Turn });
        Assert.Equal(new Point(-7.5, 8.1), Assert.Single(copy.Trees));
    }

    [Fact]
    public void ARealRouteHasHousesAndAClearTrack()
    {
        using var stream = File.OpenRead(Repository.Route + ".scenery");
        var graph = new TrackGraph(NetworkData.FromJson(File.ReadAllText(Repository.Route + ".json")));
        var planting = new Planting(Scenery.Read(stream), graph);
        Assert.True(planting.Buildings(-10_000, -10_000, 20_000).Count() > 1000);
        var station = graph.Data.Stations[0];
        Assert.All(planting.Plants(station.X - 200, station.Z - 200, 400),
            p => Assert.True(Enumerable.Range(0, graph.Count).Min(i => (graph[i] - new Point(p.X, p.Z)).Length) >= Planting.TrackClearance / 2));
    }

    [Fact]
    public void RejectsBrokenFiles()
    {
        using var file = new MemoryStream();
        Flat.Write(file);
        file.Position = 0;
        Assert.Throws<InvalidDataException>(() => Scenery.Read(file));
    }

    [Fact]
    public void TheGroundHasHumpsButNotBesideATrack()
    {
        var planting = new Planting(Covered(LandCover.Park), new TrackGraph(Line()));
        Assert.All(Enumerable.Range(-20, 40), i => Assert.Equal(0, planting.Hump(i * 3, 5)));
        var away = Enumerable.Range(-20, 40).Select(i => planting.Hump(i * 3, 60)).ToList();
        Assert.True(away.Max() > 0.05 && away.Min() < -0.05);
        Assert.All(away, h => Assert.InRange(h, -0.3, 0.3));
    }

    [Fact]
    public void KnowsHowCloseATrackIsToAHouse()
    {
        var planting = new Planting(Covered(LandCover.Town), new TrackGraph(Line()));
        var house = new Building(0, 10, 10, 10, 0, 8, 0, BuildingUse.Block);
        Assert.True(planting.IsNearTrack(house, 6));
        Assert.False(planting.IsNearTrack(house, 4));
    }

    [Fact]
    public void GrassGrowsUpToTheBallastButNotInIt()
    {
        var planting = new Planting(Covered(LandCover.Park), new TrackGraph(Line()));
        Assert.False(planting.HasGrass(0, 0));
        Assert.False(planting.HasGrass(0, 2.5));
        Assert.True(planting.HasGrass(0, 5));
    }

    [Fact]
    public void WoodsStayClearOfTheTrackButNotOfATunnel()
    {
        var scenery = Covered(LandCover.MixedForest);
        var beside = new Planting(scenery, new TrackGraph(Line())).Plants(-200, -200, 400).ToList();
        Assert.InRange(beside.Count, 2000, 3300); // 16 hectares, one place per 49 m2
        Assert.All(beside, p => Assert.True(Math.Abs(p.Z) > Planting.TrackClearance - 0.5));
        Assert.Contains(beside, p => Math.Abs(p.Z) < 12);
        Assert.Contains(beside, p => p.Kind == PlantKind.Conifer);
        Assert.Contains(beside, p => p.Kind == PlantKind.Broadleaf);

        var above = new Planting(scenery, new TrackGraph(Line(tunnel: true))).Plants(-200, -200, 400);
        Assert.Contains(above, p => Math.Abs(p.Z) < 5);
    }

    [Fact]
    public void TilesGiveTheSamePlantsAsTheWhole()
    {
        var planting = new Planting(Covered(LandCover.Park, trees: [new(100, 100), new(33, 47)]), new TrackGraph(Line()));
        var whole = planting.Plants(0, 0, 200).OrderBy(p => p.X).ToList();
        var tiles = new[] { (0, 0), (100, 0), (0, 100), (100, 100) }.SelectMany(t => planting.Plants(t.Item1, t.Item2, 100));
        Assert.Equal(whole, tiles.OrderBy(p => p.X));
    }

    [Fact]
    public void NothingGrowsInBuildingsAndNoBuildingStandsOnTheTrack()
    {
        var hall = new Building(0, 100, 80, 40, 0.5, 8, 0, BuildingUse.Hall);
        var overTrack = new Building(200, 6, 30, 14, 0, 8, 0, BuildingUse.Block);
        var beside = new Building(-200, 12, 30, 14, 0, 8, 0, BuildingUse.Block);
        var planting = new Planting(Covered(LandCover.BroadleafForest, [hall, overTrack, beside], [new(0, 100)]), new TrackGraph(Line()));
        Assert.Equal([beside, hall], planting.Buildings(-500, -500, 1000).OrderBy(b => b.X));
        var (sin, cos) = Math.SinCos(hall.Turn);
        Assert.DoesNotContain(planting.Plants(-100, 0, 200), p => Math.Abs(p.X * cos + (p.Z - 100) * sin) < 40
            && Math.Abs((p.Z - 100) * cos - p.X * sin) < 20);
    }

    [Fact]
    public void TheSmallestAreaDecidesWhatCoversTheGround()
    {
        var scenery = Read(
            Way(1, "\"natural\":\"wood\",\"leaf_type\":\"needleleaved\"", -50, 100, 50, 200),
            Way(2, "\"leisure\":\"park\"", -200, 50, 200, 300),
            Way(3, "\"landuse\":\"farmland\"", -400, 20, 400, 400),
            Way(4, "\"natural\":\"beach\"", -400, -400, 400, -300));
        Assert.Equal(LandCover.ConiferForest, scenery.CoverAt(0, 150));
        Assert.Equal(LandCover.Park, scenery.CoverAt(100, 150));
        Assert.Equal(LandCover.Field, scenery.CoverAt(300, 150));
        Assert.Equal(LandCover.Sand, scenery.CoverAt(0, -350));
        Assert.Equal(LandCover.Unknown, scenery.CoverAt(0, -100));
        Assert.Empty(scenery.Buildings);
    }

    [Fact]
    public void BuildingsBecomeBoxesWithTheRidgeAlongTheLongSide()
    {
        var scenery = Read(
            Way(1, "\"building\":\"house\",\"building:levels\":\"2\"", 100, 100, 108, 112),
            Way(2, "\"building\":\"roof\"", 200, 100, 220, 120),
            Way(3, "\"building\":\"industrial\",\"height\":\"9 m\"", 300, 100, 360, 140));
        Assert.Equal(2, scenery.Buildings.Count);
        var house = scenery.Buildings[0];
        Assert.Equal((104, 106), (Math.Round(house.X, 2), Math.Round(house.Z, 2)));
        Assert.Equal((12, 8), (Math.Round(house.Width, 2), Math.Round(house.Depth, 2)));
        Assert.Equal(1, Math.Abs(Math.Sin(house.Turn)), 6); // runs from north to south
        Assert.Equal(6.5, house.Height);
        var hall = scenery.Buildings[1];
        Assert.Equal((9, 0, BuildingUse.Hall), (hall.Height, hall.Roof, hall.Use));
    }

    [Fact]
    public void TownsWithoutBuildingsOnTheMapGetSome()
    {
        var town = Way(1, "\"landuse\":\"residential\"", -400, 50, 400, 400);
        var made = Read(town).Buildings;
        Assert.InRange(made.Count, 200, 450);
        Assert.All(made, b => Assert.InRange(b.Z, 50, 400));

        // Around a real building the map is trusted.
        var mixed = Read(town, Way(2, "\"building\":\"yes\"", -300, 200, -290, 210)).Buildings;
        Assert.InRange(mixed.Count, 100, made.Count - 30);
        Assert.DoesNotContain(mixed.Skip(1), b => Math.Abs(b.X + 295) < 80 && Math.Abs(b.Z - 205) < 80);

        // A village that is only a name.
        var village = Read("{\"type\":\"node\",\"id\":1,\"lat\":0.0027,\"lon\":0,\"tags\":{\"place\":\"village\"}}");
        Assert.InRange(village.Buildings.Count, 50, 200);
        Assert.Equal(LandCover.Town, village.CoverAt(0, -300));
    }

    [Fact]
    public void RowsOfTreesBecomeSingleTrees()
    {
        var row = $"{{\"type\":\"way\",\"id\":1,\"tags\":{{\"natural\":\"tree_row\"}},\"geometry\":{Ring(0, 100, 90, 190)}}}";
        var trees = Read(row, "{\"type\":\"node\",\"id\":1,\"lat\":0,\"lon\":0.001,\"tags\":{\"natural\":\"tree\"}}").Trees;
        Assert.InRange(trees.Count, 40, 42); // 360 m with 9 m between them, and the single one
    }

    [Fact]
    public void LongSectionsAreAskedForInPieces()
    {
        var section = new NetworkSection { Id = "s-1", Stations = [1, 2], Distances = [0, 22_239], Line = [5_000_000, 600_000, 20_000, 0] };
        var pieces = OverpassClient.LandPieces(section);
        Assert.Equal(3, pieces.Count);
        Assert.Equal(section.Points[0], pieces[0][0]);
        Assert.Equal(section.Points[^1], pieces[^1][^1]);
        Assert.All(pieces.Zip(pieces.Skip(1)), p => Assert.Equal(p.First[^1], p.Second[0]));
        Assert.All(pieces, p => Assert.InRange(p[0].DistanceTo(p[^1]), 1, 8001));
    }
}
