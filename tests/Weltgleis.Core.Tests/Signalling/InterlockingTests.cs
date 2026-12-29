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
    private static Signal SignalBeforeASwitch(Func<double, double> line, int side, bool takeBranch)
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
                new() { Id = 2, Nodes = [at.Id, .. branch.Select(n => n.Id)] },
            ],
            Signals = [At(10, signal.X, signal.Z, Main)],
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

    [Fact]
    public void SlowSignalsNameTheSpeed()
    {
        var signal = SignalBeforeASwitch(_ => 0, 1, true);
        Assert.Equal("Hp2", signal.AspectName);
        Assert.Equal(40, signal.SlowSpeedKmh);
    }
    [Fact]
    public void ASignalThatCannotShowSlowShowsProceed()
    {
        var box = Line(At(10, 500, 0, "main=DE-ESO:hp main:states=DE-ESO:hp0;DE-ESO:hp1"));
        Drive(box, 0);
        Assert.Equal("Hp1", Of(box, 10).AspectName);
    }

    [Theory]
    [InlineData("DE-ESO:hp0;DE-ESO:hp2", "Hp2", 40)]
    [InlineData("DE-ESO:hp0;DE-ESO:sh1", "Sh1", 25)]
    public void ASignalShowsOnlyWhatItIsBuiltFor(string states, string aspect, double speed)
    {
        var box = Line(At(10, 500, 0, $"{Main} main:states={states}"));
        Drive(box, 0);
        Assert.Equal(Indication.Slow, Of(box, 10).State);
        Assert.Equal(aspect, Of(box, 10).AspectName);
        Assert.Equal(speed, Of(box, 10).SlowSpeedKmh);
    }

    [Fact]
    public void TheMastStandsBesideTheTrackOnTheSideTheMapNames()
    {
        var box = Line(At(10, 500, 0, Main), At(20, 1500, 0, $"{Main} position=left"));
        Assert.Equal(2.7, Of(box, 10).Offset, 3);
        Assert.Equal(-2.7, Of(box, 20).Offset, 3);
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
