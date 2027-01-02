using Weltgleis.Core.Braking;
using Weltgleis.Core.Cabin;
using Weltgleis.Core.Network;
using Weltgleis.Core.Protection;
using Weltgleis.Core.Signalling;
using Weltgleis.Core.Simulation;
using Weltgleis.Core.Track;
using Weltgleis.Core.Variables;
using Weltgleis.Core.Vehicles;
using Weltgleis.Protection.Germany;

namespace Weltgleis.Core.Tests.Protection;

/// <summary>Sifa, PZB and magnets in a real train on a real line.</summary>
public class GermanProtectionTests
{
    private const double Stop = 5500; // m along the route, where the journey ends

    private static readonly SignalRules Rules = SignalRules.FromJson(File.ReadAllText(Path.Combine(Repository.Root, "content", "signals", "de-eso.json")));

    private static SignalData At(long id, double x, string tags) => new()
    {
        Id = id,
        X = x,
        Z = 0,
        Dx = 1,
        Dz = 0,
        Tags = tags.Split(' ').Select(t => t.Split('=')).ToDictionary(t => t[0], t => t[1]),
    };

    /// <summary>A train on a straight line heading east. The route begins 305 m behind x = 0.</summary>
    private sealed class Line
    {
        public const double Offset = 305;

        public Line(ProtectionLevel level, double x, double kmh, params SignalData[] signals)
        {
            var nodes = Enumerable.Range(0, 73).Select(i => new NodeData(i + 1, -600 + 100 * i, 0)).ToArray();
            var route = RouteLine.Between(new TrackGraph(new NetworkData
            {
                Format = 1,
                Name = "Test",
                Attribution = "none",
                OriginLatitude = 0,
                OriginLongitude = 0,
                From = "A",
                To = "B",
                Stations = [new(1, "A", 0, 0), new(2, "B", 5200, 0)],
                Nodes = nodes,
                Ways = [new() { Id = 1, Nodes = nodes.Select(n => n.Id).ToArray(), Electrified = true }],
                Signals = signals,
            }));
            Box = new(route, Rules);
            Train = new([TestTrains.Locomotive, .. Enumerable.Repeat(TestTrains.Coach, 4)], route, x + Offset);
            Train.Controls.Reverser = 1;
            (Train.Controls.AfbSpeed, Train.Controls.CombinedLever) = (kmh / 3.6, kmh > 0 ? 1 : 0);
            Train.SetSpeed(kmh / 3.6);
            Protection = new(Train, Box.Signals, level);
            Train.Protection = Protection;
            Protection.Register(Variables);
            TrainVariables.Register(Variables, Train);
            Box.Update(Train.Position, Stop);
            // Past the start of the journey.
            Run(0.1);
            Press("cab.pzb.release");
        }

        public Interlocking Box { get; }
        public TrainSimulation Train { get; }
        public GermanProtection Protection { get; }
        public VariableRegistry Variables { get; } = new();

        public void Hold(long id)
        {
            Box.Hold(id, true);
            Box.Update(Train.Position, Stop);
        }

        /// <summary>As the game does it: the train moves, then the signals follow.</summary>
        public void Run(double seconds)
        {
            for (var i = 0; i < Math.Round(seconds * 30); i++)
            {
                Train.Advance(1 / 30.0);
                Box.Update(Train.Position, Stop);
            }
        }

        public void RunTo(double x)
        {
            for (var i = 1; i < 100_000 && Train.Position < x + Offset && Train.Speed > 0; i++)
            {
                Run(1 / 30.0);
                Variables["cab.sifa.pedal"].TryWrite(i % 600 == 0 ? 1 : 0); // the driver stays awake
            }
        }

        public void Press(string name, double seconds = 0.3)
        {
            Assert.True(Variables[name].TryWrite(1));
            Run(seconds);
            Variables[name].TryWrite(0);
        }

        public double this[string name] => Variables[name].Value;
    }

    private const string Distant = "distant=DE-ESO:vr", Main = "main=DE-ESO:hp main:function=entry";

    [Fact]
    public void AnAnnouncedStopIsWatched()
    {
        var line = new Line(ProtectionLevel.Full, 400, 40, At(1, 1000, Distant), At(2, 2000, Main));
        line.Hold(2);
        line.RunTo(1005);
        Assert.Equal(165, line["cab.pzb.limit_kmh"], 1);
        line.Press("cab.pzb.acknowledge");
        Assert.Equal(1, line["cab.pzb.lamp_1000"]);
        line.RunTo(1735);
        Assert.Equal((85, 0), (Math.Round(line["cab.pzb.limit_kmh"]), line["cab.pzb.lamp_500"]));
        line.RunTo(1745); // 260 m before the main signal
        Assert.Equal(1, line["cab.pzb.lamp_500"]);
        Assert.InRange(line["cab.pzb.limit_kmh"], 63, 65);
    }

    [Fact]
    public void AClearSignalSwitchesItsMagnetsOff()
    {
        var line = new Line(ProtectionLevel.Full, 400, 40, At(1, 1000, Distant), At(2, 2000, Main));
        line.RunTo(2010);
        Assert.True(line.Train.Position > 2300);
        Assert.Equal((0, 0), (line["cab.pzb.limit_kmh"], line["cab.pzb.brakes"]));
    }

    [Theory]
    [InlineData(ProtectionLevel.Off, false)]
    [InlineData(ProtectionLevel.Vigilance, false)]
    [InlineData(ProtectionLevel.Full, true)]
    public void PassingASignalAtStopEndsInAForcedBraking(ProtectionLevel level, bool stops)
    {
        var line = new Line(level, 900, 40, At(2, 1000, "main=DE-ESO:hp"));
        line.Hold(2);
        line.Run(28);
        Assert.Equal(1, line.Box.PassedAtStop);
        Assert.Equal(stops, line.Train.Speed == 0);
        Assert.Equal(stops ? TractionLock.Protection : TractionLock.None, line.Train.TractionLock);
        Assert.Equal(stops, line.Train.Leader.PipePressure < 1);
        if (!stops) return;
        line.Press("cab.pzb.release");
        line.Run(20);
        Assert.Equal(TractionLock.None, line.Train.TractionLock);
    }

    [Theory]
    [InlineData("distant=DE-ESO:vr distant:repeated=yes", 0)]
    [InlineData("distant=DE-ESO:vr distant:deactivated=yes", 0)]
    [InlineData("distant=DE-ESO:ks", 1)]
    [InlineData("distant=DE-ESO:db:ne2", 1)]
    [InlineData("speed_limit_distant=DE-ESO:lf6 speed_limit_distant:speed=60", 0)]
    public void OnlySomeSignalsHaveA1000HzMagnet(string tags, int expected)
    {
        var line = new Line(ProtectionLevel.Full, 900, 40, At(1, 1000, tags), At(2, 2000, Main));
        line.Hold(2);
        Assert.Equal(expected, new Magnets(line.Box.Signals).Between(1300, 1310).Count(m => m == Magnet.Hz1000));
    }

    [Fact]
    public void ABoardOnADistantSignalIsNotASecondMagnet()
    {
        var line = new Line(ProtectionLevel.Full, 900, 40, At(1, 1000, Distant), At(3, 1002, "distant=DE-ESO:db:ne2"), At(2, 2000, Main));
        line.Hold(2);
        Assert.Equal([Magnet.Hz1000], new Magnets(line.Box.Signals).Between(1300, 1310));
    }

    [Theory]
    [InlineData("entry", 1)]
    [InlineData("exit", 1)]
    [InlineData("intermediate", 1)]
    [InlineData("block", 0)]
    public void BlockSignalsHaveNo500HzMagnet(string function, int expected)
    {
        var line = new Line(ProtectionLevel.Full, 900, 40, At(2, 2000, "main=DE-ESO:hp main:function=" + function));
        line.Hold(2);
        Assert.Equal(expected, new Magnets(line.Box.Signals).Between(2040, 2050).Count());
    }

    [Fact]
    public void ASignalInBetweenLeavesNoRoomForA500HzMagnet()
    {
        var line = new Line(ProtectionLevel.Full, 900, 40, At(1, 1900, Main), At(2, 2000, Main));
        line.Hold(2);
        Assert.Empty(new Magnets(line.Box.Signals).Between(2040, 2050));
    }

    [Fact]
    public void ACombinedSignalAtStopHasOnlyThe2000HzMagnet()
    {
        var line = new Line(ProtectionLevel.Full, 900, 40, At(1, 1000, "combined=DE-ESO:ks"), At(2, 2000, Main));
        line.Hold(2);
        Assert.Equal([Magnet.Hz1000], new Magnets(line.Box.Signals).Between(1300, 1310));
        line.Hold(1);
        Assert.Equal([Magnet.Hz2000], new Magnets(line.Box.Signals).Between(1300, 1310));
    }

    [Fact]
    public void TheSifaStopsASleepingDriver()
    {
        var line = new Line(ProtectionLevel.Vigilance, 300, 60);
        line.Train.Controls.CombinedLever = 0.3;
        line.Run(34.5);
        Assert.Equal((1, 1), (line["cab.sifa.lamp"], line["cab.sifa.tone"]));
        Assert.True(line.Train.TractiveForce > 0);
        line.Run(60);
        Assert.Equal(0, line.Train.Speed);
        Assert.Equal(0, line.Train.TractiveForce);
        line.Press("cab.sifa.pedal");
        Assert.True(line.Protection.Brakes); // the lever still asks for power
        line.Train.Controls.CombinedLever = 0;
        line.Press("cab.sifa.pedal");
        Assert.False(line.Protection.Brakes);
    }

    [Fact]
    public void SwitchedOffNothingChanges()
    {
        double Distance(bool equipped)
        {
            var line = new Line(ProtectionLevel.Off, 300, 60, At(1, 700, Distant), At(2, 1500, Main));
            line.Hold(2);
            if (!equipped) line.Train.Protection = null;
            line.Train.Controls.CombinedLever = 0.5;
            line.Run(100);
            Assert.Null(line.Protection.Notice);
            Assert.All(line.Variables.All.Where(v => v.Name.StartsWith("cab.pzb") || v.Name.StartsWith("cab.sifa")), v => Assert.Equal(0, v.Value));
            return line.Train.Position;
        }
        Assert.Equal(Distance(false), Distance(true));
    }

    [Theory]
    [InlineData(ProtectionLevel.Off, 0, 0)]
    [InlineData(ProtectionLevel.Vigilance, 1, 1)]
    [InlineData(ProtectionLevel.Full, 7, 4)]
    public void TheSettingDecidesWhatIsInTheCab(ProtectionLevel level, int lamps, int controls)
    {
        var protection = new Line(level, 300, 0).Protection;
        Assert.Equal((lamps, controls), (protection.Lamps.Count, protection.Controls.Count));
        var registry = GermanProtection.Example();
        Assert.All(protection.Lamps, l => Assert.True(registry.TryGet(l.Variable, out _)));
        Assert.All(protection.Controls, c => Assert.True(registry[c.Variable].IsWritable));
    }

    [Fact]
    public void WithoutACabInFrontNobodyIsWatched()
    {
        var train = new TrainSimulation([TestTrains.Coach, TestTrains.Locomotive], new UniformTrack());
        Assert.Empty(new GermanProtection(train, [], ProtectionLevel.Full).Lamps);
    }

    [Theory]
    [InlineData(8, BrakeMode.P, 85)]
    [InlineData(8, BrakeMode.G, 55)]
    public void TheLampOfTheTypeFollowsTheTrain(int coaches, BrakeMode mode, int lamp)
    {
        var train = TestTrains.Passenger(coaches);
        train.SetBrakeMode(mode);
        train.Controls.Reverser = 1;
        var registry = new VariableRegistry();
        var protection = new GermanProtection(train, [], ProtectionLevel.Full);
        protection.Register(registry);
        train.Protection = protection;
        train.Advance(0.1);
        Assert.Equal(1, registry[$"cab.pzb.lamp_{lamp}"].Value);
    }

    [Fact]
    public void ACabCanUseItsLampsAndButtons()
    {
        var json = """{ "format": 1, "lamps": [ { "part": "lamp", "on": "cab.pzb.lamp_1000", "colour": "#ffd000" } ] }""";
        var definition = CabDefinition.FromJson(json, strict: false);
        Assert.Empty(new Cab(definition, GermanProtection.Example()).Problems);
    }
}
