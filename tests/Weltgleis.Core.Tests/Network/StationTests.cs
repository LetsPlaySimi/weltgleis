using System.IO.Compression;
using Weltgleis.Core.Network;
using Weltgleis.Core.Terrain;
using Weltgleis.Geo;

namespace Weltgleis.Core.Tests.Network;

public class StationTests
{
    private const double Degree = 111_194.93; // m, with the earth radius of the projection

    /// <summary>Two level tracks from west to east, 1 km long, at the given places north or south of the origin.</summary>
    private static NetworkData Tracks(double first, double second, bool bridge = false, bool tunnel = false) => new()
    {
        Format = NetworkData.CurrentFormat,
        Name = "Test",
        Attribution = "",
        OriginLatitude = 0,
        OriginLongitude = 0,
        From = "Neustadt",
        To = "B",
        Nodes = [new(1, -500, first), new(2, 500, first), new(3, -500, second), new(4, 500, second)],
        Ways = [new() { Id = 1, Nodes = [1, 2], Bridge = bridge, Tunnel = tunnel }, new() { Id = 2, Nodes = [3, 4], Bridge = bridge, Tunnel = tunnel }],
        Stations = [new(1, "Neustadt", 0, 0), new(2, "B", 450, 0)],
    };

    private static Platform Platform(double north, double south) => new("Neustadt", "1;2", "DE", 0, 0, 0,
        [.. Enumerable.Range(0, 21).Select(i => new Point(i * 5, north))], [.. Enumerable.Range(0, 21).Select(i => new Point(i * 5, south))]);

    private static readonly TerrainGrid Flat = TerrainGrid.Create(-500, -500, 10, 101, 101, 0, (_, _) => 0);

    private static Scenery Bare(params Road[] roads) => new(-500, -500, 10, 100, 100, new LandCover[10_000], [], []) { Roads = roads };

    private static string Node(double x, double z) => FormattableString.Invariant($"{{\"lat\":{-z / Degree:0.00000000},\"lon\":{x / Degree:0.00000000}}}");

    private static string Way(int id, string tags, params (double X, double Z)[] points) =>
        $"{{\"type\":\"way\",\"id\":{id},\"tags\":{{{tags}}},\"geometry\":[{string.Join(',', points.Select(p => Node(p.X, p.Z)))}]}}";

    private static (double, double)[] Box(double west, double north, double east, double south) =>
        [(west, north), (east, north), (east, south), (west, south), (west, north)];

    private static Scenery Read(NetworkData network, params string[] elements)
    {
        var land = new LandReader(0, 0);
        land.Add($"{{\"elements\":[{string.Join(',', elements)}]}}");
        return land.Build(network, Flat);
    }

    [Fact]
    public void AnIslandPlatformFillsTheSpaceBetweenItsTracks()
    {
        // On the map there is a gap of 2.5 m in the north, and in the south it reaches over the edge of the track.
        var piece = Assert.Single(PlatformLayout.Build([Platform(-3, 5)], new TrackGraph(Tracks(-5.5, 6))));
        Assert.Equal(21, piece.Cuts.Count);
        Assert.All(piece.Cuts, c =>
        {
            Assert.True(c.LeftTrack && c.RightTrack);
            Assert.Equal(-5.5 + PlatformLayout.EdgeDistance, c.Left.Z, 2);
            Assert.Equal(6 - PlatformLayout.EdgeDistance, c.Right.Z, 2);
        });
    }

    [Fact]
    public void APlatformBesideOneTrackKeepsItsBack()
    {
        var piece = Assert.Single(PlatformLayout.Build([Platform(2, 7)], new TrackGraph(Tracks(0, -4))));
        Assert.All(piece.Cuts, c =>
        {
            Assert.Equal((true, false), (c.LeftTrack, c.RightTrack));
            Assert.Equal(7, c.Right.Z, 2);
        });
    }

    [Fact]
    public void ThereAreNoPlatformsWithoutTracksOrInTunnels()
    {
        Assert.Empty(PlatformLayout.Build([Platform(100, 104)], new TrackGraph(Tracks(0, -4))));
        Assert.Empty(PlatformLayout.Build([Platform(2, 7)], new TrackGraph(Tracks(0, -4, tunnel: true))));
    }

    [Fact]
    public void FindsThePlaceUnderTheRoofOfAPlatform()
    {
        // From x = 0 to 100, between tracks at -5.5 and 6, with a roof over the middle half.
        var pieces = PlatformLayout.Build([Platform(-3, 5) with { RoofFrom = 0.25, RoofTo = 0.75 }], new TrackGraph(Tracks(-5.5, 6)));
        var place = Assert.NotNull(PlatformLayout.UnderRoof(pieces, new(52, 1), 0.75));
        Assert.Equal("Neustadt", place.Platform.Station);
        Assert.Equal((52, 1, 0), (Math.Round(place.At.X, 2), Math.Round(place.At.Z, 2), Math.Round(place.Rail, 2)));
        // Too close to the edge, which is at -3.8, and further in.
        Assert.Equal(-3.05, Assert.NotNull(PlatformLayout.UnderRoof(pieces, new(52, -3.7), 0.75)).At.Z, 2);
        Assert.Null(PlatformLayout.UnderRoof(pieces, new(10, 1), 0.75));   // on the platform, but in the open
        Assert.Null(PlatformLayout.UnderRoof(pieces, new(52, -4.5), 0.75)); // beside it
        Assert.Null(PlatformLayout.UnderRoof(pieces, new(152, 1), 0.75));
        // Too narrow to stay away from both edges.
        Assert.Equal(0.25, Assert.NotNull(PlatformLayout.UnderRoof(pieces, new(52, 4), 20)).At.Z, 2);
    }

    [Fact]
    public void ReadsPlatformsWithNameCountryAndRoof()
    {
        const string station = """{"type":"node","id":1,"lat":0,"lon":0,"tags":{"railway":"station","name":"Neustadt"}}""";
        const string country = """{"type":"country","id":5,"tags":{"ISO3166-1":"DE"}}""";
        var scenery = Read(Tracks(0, -4), station, country,
            Way(1, "\"railway\":\"platform\",\"ref\":\"1;2\",\"height\":\"0.55\"", Box(-100, 2, 100, 7)),
            Way(2, "\"public_transport\":\"platform\",\"bus\":\"yes\"", Box(-100, 20, -80, 23)),
            Way(3, "\"building\":\"roof\"", Box(-50, 1, 50, 8)),
            Way(4, "\"railway\":\"platform\"", (-60, -7), (60, -7)));
        Assert.Equal(2, scenery.Platforms.Count);
        var area = scenery.Platforms[0];
        Assert.Equal(("Neustadt", "1;2", "DE", 0.55), (area.Station, area.Tracks, area.Country, area.Height));
        Assert.All(area.Left.Zip(area.Right), c => Assert.Equal(5, (c.First - c.Second).Length, 2));
        Assert.Equal(0.25, area.RoofFrom, 0.03);
        Assert.Equal(0.75, area.RoofTo, 0.03);
        Assert.Equal((0, 0, 0), (scenery.Platforms[1].RoofFrom, scenery.Platforms[1].RoofTo, scenery.Platforms[1].Height));
        Assert.Empty(scenery.Buildings);
    }

    [Fact]
    public void StairsDoNotCutAPlatform()
    {
        string Member(string role, (double X, double Z)[] ring) =>
            $"{{\"type\":\"way\",\"role\":\"{role}\",\"geometry\":[{string.Join(',', ring.Select(p => Node(p.X, p.Z)))}]}}";
        var scenery = Read(Tracks(0, 12), $"{{\"type\":\"relation\",\"id\":1,\"tags\":{{\"type\":\"multipolygon\",\"railway\":\"platform\"}},\"members\":["
            + $"{Member("outer", Box(-50, 2, 50, 10))},{Member("inner", Box(-10, 4, 10, 8))}]}}");
        var platform = Assert.Single(scenery.Platforms);
        Assert.All(platform.Left.Zip(platform.Right), c => Assert.Equal(8, (c.First - c.Second).Length, 2));
    }

    [Fact]
    public void RoadsStopAtATrackButPassUnderABridge()
    {
        var road = new Road([new(0, -100), new(0, 100)], 6, RoadSurface.Asphalt, Bridge: false);
        var stopped = new RoadLayout([road], new TrackGraph(Tracks(0, 200))).Pieces;
        Assert.DoesNotContain(stopped, p => Math.Abs(p.Middle.Z) < 3);
        Assert.Contains(stopped, p => p.Middle.Z < -90);
        Assert.Contains(stopped, p => p.Middle.Z > 90);
        Assert.All(stopped, p => Assert.Equal(6, (p.LeftA - p.RightA).Length, 2));

        var under = new RoadLayout([road], new TrackGraph(Tracks(0, 200, bridge: true))).Pieces;
        Assert.Contains(under, p => Math.Abs(p.Middle.Z) < 3);
    }

    [Fact]
    public void ABridgeOverTheLineLeavesRoomForTrains()
    {
        var road = new Road([new(0, -60), new(0, 60)], 6, RoadSurface.Asphalt, Bridge: true);
        Assert.Empty(new RoadLayout([road], new TrackGraph(Tracks(0, 200))).Pieces);
        var low = Assert.Single(new RoadLayout([road], new TrackGraph(Tracks(0, 200)), (_, _) => 1).Bridges).Cuts;
        Assert.All(low.Where(c => Math.Abs(c.Left.Z) < 2), c => Assert.InRange(c.Height, 6.5, 7.5));
        Assert.InRange(low[0].Height, 1, 3);
        // Where the ground is high enough, the bridge is simply straight.
        var high = Assert.Single(new RoadLayout([road], new TrackGraph(Tracks(0, 200)), (_, z) => 9 + z / 60).Bridges).Cuts;
        Assert.Equal(8, high[0].Height, 6);
        Assert.Equal(9, high[high.Count / 2].Height, 1);
    }

    [Fact]
    public void RoadsLeadUpToABridgeWithoutAStep()
    {
        // The terrain model shows a hollow of 8 m around the track, 30 m to each side, and nothing of the ramps in it.
        static double Hollow(double x, double z) => Math.Abs(z) < 30 ? -8 : 0;
        var graph = new TrackGraph(Tracks(0, 200));
        Road Part(double from, double to, bool bridge = false) => new([new(0, from), new(0, to)], 6, RoadSurface.Asphalt, bridge);
        var side = new Road([new(0, 40), new(200, 40)], 4, RoadSurface.Asphalt, false);
        var layout = new RoadLayout([Part(-300, -12), Part(-12, 12, bridge: true), Part(12, 40), Part(40, 300), side], graph, Hollow);

        var cuts = Assert.Single(layout.Bridges).Cuts;
        Assert.All(cuts, c => Assert.InRange(c.Height, 5, 7.5)); // the rails are at 0 in this test
        foreach (var end in new[] { cuts[0], cuts[^1] })
        {
            var next = layout.Pieces.Where(p => p.IsRamp).SelectMany(p => new[]
                { ((p.LeftA + p.RightA) * 0.5, p.HeightA), ((p.LeftB + p.RightB) * 0.5, p.HeightB) })
                .Single(p => (p.Item1 - end.Middle).Length < 0.01);
            Assert.Equal(end.Height, next.Item2, 6);
        }
        // Nowhere steeper than a ramp, along the road and into the side road, until it lies on the ground again.
        Assert.All(layout.Pieces.Where(p => p.IsRamp), p =>
            Assert.True(Math.Abs(p.HeightA - p.HeightB) <= 0.081 * ((p.LeftA + p.RightA) * 0.5 - (p.LeftB + p.RightB) * 0.5).Length));
        Assert.Contains(layout.Pieces, p => p.IsRamp && p.Middle.X > 10);
        Assert.All(layout.Pieces.Where(p => Math.Abs(p.Middle.Z) > 150), p => Assert.False(p.IsRamp));
    }

    [Fact]
    public void ARampHasNoDipWhereTheGroundIsHighAgainSoon()
    {
        // The ground is 8 m up, but falls away 10 m before the bridge begins.
        var layout = new RoadLayout([new([new(0, -12), new(0, 12)], 6, RoadSurface.Asphalt, true), new([new(0, 12), new(0, 100)], 6, RoadSurface.Asphalt, false),
            new([new(0, -100), new(0, -12)], 6, RoadSurface.Asphalt, false)], new TrackGraph(Tracks(0, 200)), (_, z) => Math.Abs(z) < 22 ? 2 : 8);
        var end = layout.Bridges[0].Cuts[^1].Height;
        var ramps = layout.Pieces.Where(p => p.IsRamp).ToList();
        Assert.Contains(ramps, p => p.Middle.Z > 12);
        Assert.All(ramps, p => Assert.InRange(Math.Min(p.HeightA, p.HeightB), Math.Min(end, 8) - 0.01, 8.01));
    }

    [Fact]
    public void ARampStandsOnABank()
    {
        var graph = new TrackGraph(Tracks(-200, -204));
        var layout = new RoadLayout([new([new(0, -60), new(0, 0)], 6, RoadSurface.Asphalt, true), new([new(0, 0), new(0, 200)], 6, RoadSurface.Asphalt, false)],
            graph, (_, z) => z < 1 ? 6 : 0);
        Assert.Equal(6, layout.Bridges[0].Cuts[^1].Height, 6);
        var planting = new Planting(Bare(), graph, layout);
        var heights = new float[41 * 41];
        planting.LevelRoads(heights, -50, 0, 2.5, 41, 41, (_, _) => 0);
        float At(double x, double z) => heights[(int)(z / 2.5) * 41 + (int)((x + 50) / 2.5)];
        Assert.Equal(6 - 0.08 * 10, At(0, 10), 1);
        Assert.Equal(At(0, 10), At(5, 10), 1);
        Assert.InRange(At(10, 10), 2, 4);
        Assert.Equal(0, At(40, 10));
        Assert.Equal(0, At(0, 90));
    }

    [Fact]
    public void BridgesCutIntoSeveralWaysBecomeOneAndFarRoadsAreLeftOut()
    {
        const string bridge = "\"highway\":\"residential\",\"bridge\":\"yes\"";
        var scenery = Read(Tracks(0, -4), Way(1, bridge, (0, -40), (0, -2)), Way(2, bridge, (0, 40), (0, 10)), Way(3, bridge, (0, 10), (0, -2)),
            Way(4, "\"highway\":\"track\"", (100, 20), (100, 2000)), Way(5, "\"highway\":\"footway\",\"footway\":\"sidewalk\"", (0, 20), (50, 20)),
            Way(6, "\"highway\":\"service\",\"tunnel\":\"yes\"", (0, 20), (50, 20)));
        Assert.Equal(2, scenery.Roads.Count);
        var joined = Assert.Single(scenery.Roads, r => r.Bridge);
        Assert.Equal(80, (joined.Course[0] - joined.Course[^1]).Length, 1);
        var track = Assert.Single(scenery.Roads, r => !r.Bridge);
        Assert.Equal(RoadSurface.Gravel, track.Surface);
        Assert.InRange(track.Course[^1].Z, 300, 500);
    }

    [Fact]
    public void TheGroundUnderARoadIsLevelFromSideToSide()
    {
        var road = new Road([new(-100, 50), new(100, 50)], 6, RoadSurface.Asphalt, Bridge: false);
        var planting = new Planting(Bare(road), new TrackGraph(Tracks(0, -4)));
        static double Slope(double x, double z) => z * 0.3;
        var heights = Enumerable.Range(0, 41 * 41).Select(i => (float)Slope(0, i / 41 * 2.5)).ToArray();
        planting.LevelRoads(heights, 0, 0, 2.5, 41, 41, Slope);
        for (var row = 0; row < 41; row++)
        {
            var z = row * 2.5;
            Assert.Equal(Math.Abs(z - 50) < 6 ? 15 : Slope(0, z), heights[row * 41 + 10], 2);
        }
        Assert.Contains(planting.Roads(0, 0, 100), r => r.Middle.X > 90);
        Assert.Empty(planting.Roads(0, 60, 100));
    }

    [Fact]
    public void RoadsAndPlatformsSurviveTheFileAndOlderFilesStillWork()
    {
        var road = new Road([new(1.5, -2), new(30, 40.1)], 5.5, RoadSurface.Gravel, Bridge: true);
        var platform = Platform(-3, 5) with { Station = "Köln", RoofFrom = 0.25, RoofTo = 0.75 };
        using var file = new MemoryStream();
        (Bare(road) with { Platforms = [platform] }).Write(file);
        file.Position = 0;
        var copy = Scenery.Read(file);
        var (roadCopy, platformCopy) = (Assert.Single(copy.Roads), Assert.Single(copy.Platforms));
        Assert.Equal(road.Course, roadCopy.Course);
        Assert.Equal(road, roadCopy with { Course = road.Course });
        Assert.Equal(platform.Left, platformCopy.Left);
        Assert.Equal(platform.Right, platformCopy.Right);
        Assert.Equal(platform, platformCopy with { Left = platform.Left, Right = platform.Right });

        // The first format ended after the trees.
        using var plain = new MemoryStream();
        Bare().Write(plain);
        plain.Position = 0;
        using var content = new MemoryStream();
        using (var zip = new GZipStream(plain, CompressionMode.Decompress)) zip.CopyTo(content);
        var bytes = content.ToArray()[..^8];
        bytes[4] = 1;
        using var old = new MemoryStream();
        using (var zip = new GZipStream(old, CompressionLevel.Fastest, leaveOpen: true)) zip.Write(bytes);
        old.Position = 0;
        Assert.Empty(Scenery.Read(old).Roads);
    }

    [Fact]
    public void GermanStationsHaveTheirOwnStyle()
    {
        var german = StationStyle.FromJson(File.ReadAllText(Path.Combine(Repository.Root, "content", "stations", "de.json")));
        Assert.NotNull(StationStyle.For("DE", [german]).Sign);
        Assert.Equal(0.76, StationStyle.For("DE", [german]).PlatformHeight);
        Assert.Null(StationStyle.For("NL", [german]).Sign);
        Assert.Null(StationStyle.For("", [german]).Sign);
    }
}
