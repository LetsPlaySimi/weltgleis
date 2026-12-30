using Weltgleis.Core.Network;
using Weltgleis.Core.Signalling;

namespace Weltgleis.Core.Tests.Signalling;

public class InterlockingTests
{
    private static readonly SignalRules Rules = SignalRules.FromJson(File.ReadAllText(
        Path.Combine(Repository.Root, "content", "signals", "de-eso.json")));

    private static SignalData At(long id, double x, double z, string tags, double dx = 1) => new()
    {
        Id = id,
        X = x,
        Z = z,
        Dx = dx,
        Dz = 0,
        Tags = tags.Split(' ').Select(t => t.Split('=')).ToDictionary(t => t[0], t => t[1]),
    };

    private const string Main = "main=DE-ESO:hp";
    private const string Distant = "distant=DE-ESO:vr";

    /// <summary>A straight line heading east from -600 m to 3600 m, stations at 0 and 2500 m.</summary>
    private static Interlocking Line(params SignalData[] signals)
    {
        var nodes = Enumerable.Range(0, 43).Select(i => new NodeData(i + 1, -600 + 100 * i, 0)).ToArray();
        var data = new NetworkData
        {
            Format = 1,
            Name = "Test",
            Attribution = "none",
            OriginLatitude = 0,
            OriginLongitude = 0,
            From = "A",
            To = "B",
            Stations = [new(1, "A", 0, 0), new(2, "B", 2500, 0)],
            Nodes = nodes,
            Ways = [new() { Id = 1, Nodes = nodes.Select(n => n.Id).ToArray() }],
            Signals = signals,
        };
        return new Interlocking(RouteLine.Between(new TrackGraph(data)), Rules);
    }

    private static Signal Of(Interlocking box, long id) => box.Signals.Single(s => s.Data.Id == id);

    // The route starts 300 m behind the first station, so a signal at x stands at route distance x + 300.
    private static void Drive(Interlocking box, double x) => box.Update(x + 300, 2550 + 300);

    [Fact]
    public void SignalsOfTheRouteClearUpToTheDestination()
    {
        var box = Line(At(10, 500, 0, Main), At(20, 1500, 0, Main), At(30, 2700, 0, Main));
        Drive(box, 0);
        Assert.Equal(Indication.Proceed, Of(box, 10).State);
        Assert.Equal("Hp1", Of(box, 10).AspectName);
        Assert.Equal(Indication.Proceed, Of(box, 20).State);
        Assert.Equal(Indication.Stop, Of(box, 30).State); // the route ends before it
        Assert.Equal("Hp0", Of(box, 30).AspectName);
    }

    [Fact]
    public void APassedSignalReturnsToStop()
    {
        var box = Line(At(10, 500, 0, Main), At(20, 1500, 0, Main));
        Drive(box, 0);
        Drive(box, 600);
        Assert.Equal(Indication.Stop, Of(box, 10).State);
        Assert.Equal(Indication.Proceed, Of(box, 20).State);
        Assert.Equal(20, box.NextMain(900)!.Data.Id);
        Assert.Equal(0, box.PassedAtStop);
    }

    [Fact]
    public void ADistantSignalAnnouncesTheNextMainSignal()
    {
        var box = Line(At(5, 200, 0, Distant), At(10, 500, 0, Main), At(15, 1200, 0, Distant), At(20, 1500, 0, Main));
        box.Hold(20, true);
        Drive(box, 0);
        Assert.Equal("Vr1", Of(box, 5).AspectName);
        Assert.Equal("Vr0", Of(box, 15).AspectName);
        box.Hold(20, false);
        Drive(box, 0);
        Assert.Equal("Vr1", Of(box, 15).AspectName);
    }

    [Fact]
    public void KsSignalsCombineBoth()
    {
        var box = Line(At(10, 500, 0, "combined=DE-ESO:ks"), At(20, 1500, 0, "combined=DE-ESO:ks"));
        Drive(box, 0);
        Assert.Equal("Ks1", Of(box, 10).AspectName);
        box.Hold(20, true);
        Drive(box, 0);
        Assert.Equal("Ks2", Of(box, 10).AspectName);
        Assert.Equal("Hp0", Of(box, 20).AspectName);
    }

    [Fact]
    public void ADistantSignalOnTheMastOfAMainSignalAtStopIsDark()
    {
        var box = Line(At(10, 500, 0, $"{Main} {Distant}"), At(20, 1500, 0, Main));
        box.Hold(10, true);
        Drive(box, 0);
        Assert.Null(Of(box, 10).DistantAspect);
        Assert.Equal("Hp0", Of(box, 10).AspectName);
        box.Hold(10, false);
        Drive(box, 0);
        Assert.Equal("Hp1 / Vr1", Of(box, 10).AspectName);
    }

    [Fact]
    public void PassingASignalAtStopIsCounted()
    {
        var box = Line(At(10, 500, 0, Main));
        box.Hold(10, true);
        Drive(box, 400);
        Drive(box, 520);
        Drive(box, 540);
        Assert.Equal(1, box.PassedAtStop);
    }

    [Fact]
    public void ASignalForTheOtherDirectionStaysAtStop()
    {
        var box = Line(At(40, 1000, 0, Main, dx: -1));
        Drive(box, 0);
        Assert.Null(Of(box, 40).RouteDistance);
        Assert.Equal(Indication.Stop, Of(box, 40).State);
    }

    [Fact]
    public void AnOccupiedBlockKeepsItsSignalAtStop()
    {
        var box = Line(At(10, 500, 0, Main), At(20, 1500, 0, Main));
        box.Update(300, 2850, [(1000, 1100)]);
        Assert.Equal(Indication.Stop, Of(box, 10).State);
        Assert.Equal(Indication.Proceed, Of(box, 20).State);
    }

    /// <summary>
    /// A line heading east with a switch at x = 1000 where a branch leaves it, towards the east (side 1) or the
    /// west (side -1). The run starts or ends on the branch if it is taken. Returns the signal before the switch.
    /// </summary>
    private static Signal SignalBeforeASwitch(Func<double, double> line, int side, bool takeBranch,
        string tags = Main, double branchSpeedKmh = 0)
    {
        // A turnout of 300 m radius, then straight on.
        double Away(double d) => d <= 60 ? d * d / 600 : 6 + 0.2 * (d - 60);
        var main = Enumerable.Range(0, 81).Select(i => new NodeData(i + 1, 200 + 20 * i, line(200 + 20 * i))).ToArray();
        var at = main.Single(n => n.X == 1000) with { Switch = true };
        var branch = Enumerable.Range(1, 40)
            .Select(i => new NodeData(1000 + i, 1000 + side * 20 * i, line(1000 + side * 20 * i) - Away(20 * i))).ToArray();
        NodeData On(double x) => (takeBranch && (x - 1000) * side > 0 ? branch : main).Single(n => n.X == x);
        var (from, to, signal) = (On(300), On(1700), On(600));
        var data = new NetworkData
        {
            Format = 1,
            Name = "Test",
            Attribution = "none",
            OriginLatitude = 0,
            OriginLongitude = 0,
            From = "A",
            To = "B",
            Stations = [new(1, "A", from.X, from.Z), new(2, "B", to.X, to.Z)],
            Nodes = [.. main.Select(n => n.Id == at.Id ? at : n), .. branch],
            Ways =
            [
                new() { Id = 1, Nodes = main.Select(n => n.Id).ToArray() },
                new()
                {
                    Id = 2, Nodes = [at.Id, .. branch.Select(n => n.Id)],
                    SpeedForward = branchSpeedKmh / 3.6, SpeedBackward = branchSpeedKmh / 3.6,
                },
            ],
            Signals = [At(10, signal.X, signal.Z, tags)],
        };
        var line0 = RouteLine.Between(new TrackGraph(data));
        var box = new Interlocking(line0, Rules);
        box.Update(line0.Origin, line0.Destination);
        return Of(box, 10);
    }

    [Theory]
    [InlineData(1, true, Indication.Slow)]     // facing, onto the branch
    [InlineData(1, false, Indication.Proceed)] // facing, straight on
    [InlineData(-1, true, Indication.Slow)]    // trailing, out of the branch
    [InlineData(-1, false, Indication.Proceed)]
    public void OnlyTheDivergingWayOverASwitchIsSignalledSlow(int side, bool takeBranch, Indication expected)
    {
        Assert.Equal(expected, SignalBeforeASwitch(_ => 0, side, takeBranch).State);
        // On a curve of 600 m radius both legs turn, so the curve itself has to be discounted.
        Assert.Equal(expected, SignalBeforeASwitch(x => (x - 1000) * (x - 1000) / 1200, side, takeBranch).State);
    }

    private const string Zs3 = "speed_limit=DE-ESO:zs3 speed_limit:form=light speed_limit:speed=30;60;80";

    [Theory]
    [InlineData(Main, 60, "Hp2", 40)]
    [InlineData($"{Main} {Zs3}", 60, "Hp2", 60)]  // the figure that fits the switch
    [InlineData($"{Main} {Zs3}", 0, "Hp2", 30)]   // speed over the switch unknown: the lowest
    [InlineData($"combined=DE-ESO:ks {Zs3}", 60, "Ks2", 60)]
    [InlineData($"{Main} speed_limit=DE-ESO:lf7 speed_limit:form=sign speed_limit:speed=90", 60, "Hp2", 40)] // a line speed board
    public void SlowSignalsNameTheSpeed(string tags, double switchSpeed, string aspect, double expected)
    {
        var signal = SignalBeforeASwitch(_ => 0, 1, true, tags, switchSpeed);
        Assert.Equal(aspect, signal.AspectName);
        Assert.Equal(expected, signal.SlowSpeedKmh);
    }

    [Fact]
    public void AKsSignalWithoutASpeedDisplayCannotSaySlow() =>
        Assert.Equal(Indication.Proceed, SignalBeforeASwitch(_ => 0, 1, true, "combined=DE-ESO:ks").State);

    [Fact]
    public void APaintedSpeedAppliesWheneverTheSignalClears()
    {
        var signal = SignalBeforeASwitch(_ => 0, 1, false,
            "main=DE-ESO:ks speed_limit=DE-ESO:zs3 speed_limit:form=sign speed_limit:speed=80");
        Assert.Equal("Ks1", signal.AspectName);
        Assert.Equal(80, signal.SlowSpeedKmh);
        Assert.Equal(80, signal.ShownSpeed);
    }

    [Theory]
    [InlineData("minor=DE-ESO:sh minor:states=DE-ESO:hp0;DE-ESO:sh1")]
    [InlineData("main=DE-ESO:sh main:states=DE-ESO:hp0;DE-ESO:sh1")]
    public void AShuntingSignalClearsWithTheRouteItLiesIn(string tags)
    {
        var box = Line(At(5, 200, 0, Distant), At(10, 500, 0, Main), At(20, 800, 0, tags), At(30, 2700, 0, tags));
        box.Hold(10, true);
        Drive(box, 0);
        Assert.Equal("Sh0", Of(box, 20).AspectName);
        box.Hold(10, false);
        Drive(box, 0);
        Assert.Equal("Sh1", Of(box, 20).AspectName);
        Assert.Equal("Sh0", Of(box, 30).AspectName); // beyond the destination
        Assert.Equal("Vr1", Of(box, 5).AspectName);
        Drive(box, 600);
        Assert.Equal("Sh1", Of(box, 20).AspectName); // the main signal is at stop again, the route is not
        Drive(box, 900);
        Assert.Equal("Sh0", Of(box, 20).AspectName);
        Assert.Equal(0, box.PassedAtStop);
        Assert.False(Of(box, 20).IsMain);
    }
    [Fact]
    public void ASignalThatCannotShowSlowShowsProceed()
    {
        var box = Line(At(10, 500, 0, "main=DE-ESO:hp main:states=DE-ESO:hp0;DE-ESO:hp1"));
        Drive(box, 0);
        Assert.Equal("Hp1", Of(box, 10).AspectName);
    }

    [Fact]
    public void AnExitThatOnlyKnowsSlowShowsIt()
    {
        var box = Line(At(10, 500, 0, $"{Main} main:states=DE-ESO:hp0;DE-ESO:hp2"));
        Drive(box, 0);
        Assert.Equal(Indication.Slow, Of(box, 10).State);
        Assert.Equal("Hp2", Of(box, 10).AspectName);
        Assert.Equal(40, Of(box, 10).SlowSpeedKmh);
    }
    [Fact]
    public void TheMastStandsBesideTheTrackOnTheSideTheMapNames()
    {
        var box = Line(At(10, 500, 0, Main), At(20, 1500, 0, $"{Main} position=left"));
        Assert.Equal(2.7, Of(box, 10).Offset, 3);
        Assert.Equal(-2.7, Of(box, 20).Offset, 3);
        Assert.Equal((500, 2.7), (Math.Round(Of(box, 10).Mast.X, 3), Math.Round(Of(box, 10).Mast.Z, 3)));
    }

    /// <summary>Parallel level tracks from west to east at the given places, 1 km long, with the first one as the route.</summary>
    private static (Interlocking Box, TrackGraph Graph) Tracks(double[] places, params SignalData[] signals)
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
            Stations = [new(1, "A", 0, places[0]), new(2, "B", 800, places[0])],
            Nodes = places.SelectMany((z, i) => Enumerable.Range(0, 11).Select(n => new NodeData(100 * i + n + 1, n * 100, z))).ToArray(),
            Ways = places.Select((_, i) => new WayData { Id = i + 1, Nodes = Enumerable.Range(0, 11).Select(n => 100L * i + n + 1).ToArray() }).ToArray(),
            Signals = signals,
        };
        var graph = new TrackGraph(data);
        return (new Interlocking(RouteLine.Between(graph), Rules), graph);
    }

    [Fact]
    public void SignalsSideBySideShareAGantryWithPostsOutsideTheTracks()
    {
        double[] places = [0, 4, 8, 12];
        // The map is not exact, so they are not in line to the metre.
        var (box, graph) = Tracks(places, [.. places.Select((z, i) => At(i + 1, 500 + i, z, Main))]);
        var gantry = Assert.Single(SignalGantries.Build(box.Signals, graph));
        Assert.Equal([1, 2, 3, 4], gantry.Signals.Select(s => s.Signal.Data.Id));
        foreach (var (signal, at) in gantry.Signals)
        {
            Assert.Equal(501.5, at.X, 1); // all in the line of the beam
            Assert.Equal(signal.At.Z + SignalGantries.Beside, at.Z, 2);
        }
        Assert.Equal(2, gantry.Posts.Count);
        Assert.InRange(gantry.Posts.Min(p => p.Z), -4, -2.5);
        Assert.InRange(gantry.Posts.Max(p => p.Z), 14.5, 16);
        Assert.Equal(gantry.Posts.Min(p => p.Z), gantry.From.Z, 6);
        Assert.Equal(gantry.Posts.Max(p => p.Z), gantry.To.Z, 6);
    }

    [Fact]
    public void PostsStepOverTracksWithoutASignal()
    {
        var (box, graph) = Tracks([0, 4, 8, 12, 16], At(1, 500, 4, $"{Main} position=bridge"), At(2, 500, 8, $"{Main} position=bridge"));
        var gantry = Assert.Single(SignalGantries.Build(box.Signals, graph));
        Assert.All(gantry.Posts, p => Assert.All(new[] { 0, 4, 8, 12, 16 }, z => Assert.True(Math.Abs(p.Z - z) >= 2.49)));
        Assert.Equal(2, gantry.Posts.Count);
    }

    [Fact]
    public void ASingleHangingSignalHasOnePostAndSignalsWithRoomKeepTheirMasts()
    {
        var (box, graph) = Tracks([0, 4], At(1, 500, 4, $"{Main} position=bridge"), At(2, 300, 4, Main), At(3, 800, 4, Main), At(4, 800, 0, Main, dx: -1));
        var gantry = Assert.Single(SignalGantries.Build(box.Signals, graph));
        Assert.Equal(1, Assert.Single(gantry.Signals).Signal.Data.Id);
        Assert.InRange(Assert.Single(gantry.Posts).Z, 6.5, 8);
    }

    [Fact]
    public void ASignalWithoutRoomOnTheRightGoesToTheLeftUnlessTheMapSaysRight()
    {
        var (box, graph) = Tracks([0, 4], At(1, 300, 0, Main), At(2, 700, 0, $"{Main} position=right"));
        Assert.Equal(-2.7, Of(box, 1).Offset, 3);
        Assert.Equal(2, Of(box, 2).Offset, 3);
        Assert.Equal(2, Assert.Single(Assert.Single(SignalGantries.Build(box.Signals, graph)).Signals).Signal.Data.Id);
    }

    [Fact]
    public void LowSignalsStayOnTheGround()
    {
        var (box, graph) = Tracks([0, 4, 8], At(1, 500, 0, $"{Main} main:height=dwarf"), At(2, 500, 4, $"{Main} main:height=dwarf"));
        Assert.Empty(SignalGantries.Build(box.Signals, graph));
    }

    [Fact]
    public void EverySignalOfTheShippedRoutesHasRules()
    {
        foreach (var file in Directory.GetFiles(Path.Combine(Repository.Root, "content", "routes"), "*.json"))
        {
            var data = NetworkData.FromJson(File.ReadAllText(file));
            Assert.NotEmpty(data.Signals!);
            var unknown = data.Signals!.SelectMany(s => s.Tags)
                .Where(t => t.Key is "main" or "combined" or "distant" && !Rules.Types.ContainsKey(t.Value))
                .Select(t => t.Value).Distinct().ToList();
            Assert.Empty(unknown);
        }
    }
}
