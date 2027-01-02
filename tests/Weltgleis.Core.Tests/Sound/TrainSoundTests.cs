using Weltgleis.Core.Network;
using Weltgleis.Core.Protection;
using Weltgleis.Core.Simulation;
using Weltgleis.Core.Sound;
using Weltgleis.Core.Variables;
using Weltgleis.Core.Vehicles;

namespace Weltgleis.Core.Tests.Sound;

public class TrainSoundTests
{
    private const int Rate = 48000;

    private static WayData Way(long id, params long[] nodes) => new() { Id = id, Nodes = nodes, Electrified = true };

    private static RouteLine Line(NodeData[] nodes, params WayData[] ways) => RouteLine.Between(new TrackGraph(new NetworkData
    {
        Format = 1,
        Name = "Test",
        Attribution = "none",
        OriginLatitude = 0,
        OriginLongitude = 0,
        From = "A",
        To = "B",
        Nodes = nodes,
        Ways = ways,
        Stations = [new(1, "A", 0, 0), new(2, "B", 4000, 0)],
    }));

    private static RouteLine Straight { get; } = Line([new(1, -400, 0), new(2, 4400, 0)], Way(1, 1, 2));

    private static double PlaceOf(RouteLine line, double x) => line.Points.Select((p, i) => (Distance: line.DistanceOf(i), Away: Math.Abs(line.Graph[p].X - x))).MinBy(p => p.Away).Distance;

    [Fact]
    public void ASwitchHasABladeAndAFrog()
    {
        // The other track turns away with a radius of 500 m, so the tracks are one gauge apart after sqrt(2 * 500 * 1.435) m = 38 m.
        NodeData[] Nodes(int way) => [new(1, -400, 0), new(2, 2000, 0, Switch: true), new(3, 4400, 0), .. Enumerable.Range(1, 20).Select(i => new NodeData(10 + i, 2000 + way * 10 * i, 0.1 * i * i))];
        long[] away = [2, .. Enumerable.Range(11, 20)];
        var line = Line(Nodes(1), Way(1, 1, 2), Way(2, 2, 3), Way(3, away));
        var at = PlaceOf(line, 2000);
        var knocks = TrackKnocks.Along(line, [100]);
        Assert.Equal([KnockKind.Joint, KnockKind.Blade, KnockKind.Frog], knocks.Select(k => k.Kind));
        Assert.Equal(100, knocks[0].Distance);
        Assert.Equal(at, knocks[1].Distance, 1.0);
        Assert.InRange(knocks[2].Distance - at, 33, 46);

        // The same switch from the other side: first the frog, then the blades.
        var back = TrackKnocks.Along(Line(Nodes(-1), Way(1, 1, 2), Way(2, 2, 3), Way(3, away)), []);
        Assert.Equal([KnockKind.Frog, KnockKind.Blade], back.Select(k => k.Kind));
    }

    [Fact]
    public void ACrossingIsHitThreeTimes()
    {
        NodeData[] nodes = [new(1, -400, 0), new(2, 2000, 0), new(3, 4400, 0), .. Enumerable.Range(-20, 41).Where(i => i != 0).Select(i => new NodeData(50 + i, 2000 + 10 * i, 2.5 * i))];
        var line = Line(nodes, Way(1, 1, 2, 3), Way(2, [.. Enumerable.Range(-20, 41).Select(i => i == 0 ? 2L : 50 + i)]));
        var knocks = TrackKnocks.Along(line, []);
        Assert.Equal(3, knocks.Length);
        Assert.All(knocks, k => Assert.Equal(KnockKind.Crossing, k.Kind));
        // Two tracks at an angle a: the rails meet half a gauge / tan(a / 2) before and after the middle, here at 14 degrees.
        Assert.InRange(knocks[2].Distance - knocks[1].Distance, 4, 8);
        Assert.Equal(knocks[2].Distance - knocks[1].Distance, knocks[1].Distance - knocks[0].Distance, 6);
    }

    /// <summary>One layer with one recording.</summary>
    private static SoundSet Set(SoundLayer layer, SoundClip clip) => new(new SoundDefinition
    {
        Format = 1,
        Files = new() { ["a.wav"] = new("Somebody", "here", "CC0-1.0", "none") },
        Layers = [layer],
    }, _ => clip);

    private static readonly SoundLayer Hits = new()
    {
        Name = "hits",
        At = SoundPlace.Bogies,
        Hits = ["a.wav"],
        On = [KnockKind.Joint],
    };

    private static TrainSimulation Rolling(double speed, double position = 500, params VehicleDefinition[] vehicles)
    {
        var train = new TrainSimulation(vehicles, Straight, position);
        train.SetSpeed(speed);
        return train;
    }

    private static SoundClip Click => new(Rate, [30000, 0, 0]);

    private static SoundClip Noise(double seconds)
    {
        var random = new Random(1);
        return new(Rate, [.. Enumerable.Range(0, (int)(seconds * Rate)).Select(_ => (short)random.Next(-8000, 8000))]);
    }

    private static TrainSound Sound(TrainSimulation train, SoundSet set, int near = 8) =>
        new(set, [.. train.Vehicles.Select(v => new SoundingVehicle(v, "coach", null))], Rate, 7, near);

    private static readonly Listener Beside = new(20, 15, Rides: true, InCab: false);

    /// <summary>Runs a train and makes its sound. The frames of the game are as long as the list says, again and again.</summary>
    /// <returns>For every emitter all its samples.</returns>
    private static float[][] Run(TrainSound sound, TrainSimulation train, RouteLine line, double seconds, double[] frames, Func<double, Listener>? listener = null, Func<double, bool>? paused = null)
    {
        var all = sound.Emitters.Select(_ => new float[(int)(seconds * Rate)]).ToArray();
        var (time, next, last, frame, made) = (0.0, 0.0, 0.0, 0, 0);
        const int part = 480; // the other thread asks every 10 ms
        for (; made + part <= all[0].Length; made += part, time += (double)part / Rate)
        {
            while (next <= time + 1e-9)
            {
                var step = last; // a frame shows what happened during the one before
                var stands = paused?.Invoke(time) ?? false;
                if (!stands) train.Advance(step);
                sound.Observe(train, line, listener?.Invoke(time) ?? Beside, 1, stands, time);
                next += last = frames[frame++ % frames.Length];
            }
            sound.Render(part, time);
            for (var e = 0; e < all.Length; e++) sound.Emitters[e].Left.AsSpan(0, part).CopyTo(all[e].AsSpan(made));
        }
        return all;
    }

    [Theory]
    [InlineData(new[] { 0.0166 })]
    [InlineData(new[] { 0.016, 0.1, 0.016, 0.033, 0.1, 0.008 })]
    public void EveryWheelsetHitsAJointAtItsTime(double[] frames)
    {
        const double speed = 25;
        var train = Rolling(speed, 500, TestTrains.Coach, TestTrains.Coach);
        var sound = Sound(train, Set(Hits, Click));
        sound.SetKnocks([new(560, KnockKind.Joint)]);
        var heard = Run(sound, train, Straight, 5, frames).SelectMany(s => s.Select((x, i) => (x, i)).Where(p => p.x > 0.05).Select(p => (double)p.i / Rate)).Order().ToList();

        var gear = TestTrains.Coach.RunningGear;
        var axles = train.Vehicles.SelectMany(v => new[] { -1, 1 }.SelectMany(b => new[] { -1, 1 }.Select(a => v.Offset + b * gear.BogieSpacing / 2 + a * gear.AxleSpacing / 2))).Order().ToList();
        Assert.Equal(8, heard.Count);
        // The train slows down a little while it rolls. The rhythm is right to 2 ms, however uneven the frames are.
        for (var i = 1; i < 8; i++) Assert.Equal((axles[i] - axles[0]) / speed, heard[i] - heard[0], 0.002 + 0.006 * (heard[i] - heard[0]));
        Assert.Equal((60 + axles[0]) / speed, heard[0], 0.08);
    }

    [Fact]
    public void ThereAreFewEmittersForALongTrainAndNoGarbage()
    {
        var train = TestTrains.Passenger(20, Straight);
        train.SetSpeed(30);
        var layer = new SoundLayer { Name = "rolling", At = SoundPlace.Bogies, Runs = [new() { File = "a.wav" }], Volume = [new() { Input = SoundInput.Speed, Points = [[0, -60], [30, 0]] }] };
        var sound = Sound(train, Set(layer, Noise(10)), near: 6);
        // Six bogies, one for all ahead of them and one for all behind, the front of the train, the cab, the warnings and the surroundings.
        Assert.Equal(12, sound.Emitters.Count);
        sound.SetKnocks([.. Enumerable.Range(0, 200).Select(i => new Knock(i * 20, KnockKind.Joint))]);
        Run(sound, train, Straight, 2, [0.016], _ => new(200, 10, true, false));
        // The near ones are around the listener, and the others where the most of their sound comes from.
        Assert.All(sound.Emitters.Take(6), e => Assert.InRange(e.Behind, 130, 270));
        Assert.InRange(sound.Emitters[6].Behind, 60, 190);
        Assert.InRange(sound.Emitters[7].Behind, 210, 400);

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 300; i++)
        {
            sound.Observe(train, Straight, new(i, 10, true, i % 100 > 50), 1, false, 2 + i * 0.01);
            sound.Render(480, 2 + i * 0.01);
        }
        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
    }

    [Fact]
    public void RollingGetsLouderEvenlyAndStopsInPause()
    {
        var train = Rolling(20, 500, TestTrains.Coach);
        var layer = new SoundLayer { Name = "rolling", At = SoundPlace.Bogies, Runs = [new() { File = "a.wav" }], Volume = [new() { Input = SoundInput.Speed, Points = [[10, -12], [20, 0]] }] };
        var heard = Run(Sound(train, Set(layer, Noise(10))), train, Straight, 6, [0.016], paused: t => t is > 3 and < 4)[0];
        double Level(double from, double to) => Math.Sqrt(heard.Skip((int)(from * Rate)).Take((int)((to - from) * Rate)).Average(x => (double)x * x));
        var usual = Level(1, 3);
        Assert.InRange(usual, 0.1, 0.2);
        Assert.Equal(0, Level(3.3, 4));
        Assert.Equal(usual, Level(5, 6), 0.02);
        // No gaps, and no jumps where one sound is handed over to the next.
        for (var t = 1.0; t < 2.9; t += 0.02) Assert.InRange(Level(t, t + 0.02) / usual, 0.7, 1.4);
    }

    [Fact]
    public void SomebodyBesideTheTrackHearsThePitchFall()
    {
        var train = Rolling(40, 500, TestTrains.Coach);
        var tone = new SoundClip(Rate, [.. Enumerable.Range(0, 20 * Rate).Select(i => (short)(10000 * Math.Sin(2 * Math.PI * 500 * i / Rate)))]);
        var layer = new SoundLayer { Name = "tone", At = SoundPlace.Bogies, Runs = [new() { File = "a.wav" }] };
        // He stands 200 m ahead.
        var heard = Run(Sound(train, Set(layer, tone)), train, Straight, 10, [0.016], t => new(train.Position - 700, 5, Rides: false, InCab: false))[0];
        double Pitch(double from) => heard.Skip((int)(from * Rate)).Take(Rate).Zip(heard.Skip((int)(from * Rate) + 1)).Count(p => p.First < 0 && p.Second >= 0);
        Assert.Equal(500 / (1 - 40.0 / 343), Pitch(1), 6.0);
        Assert.Equal(500 / (1 + 39.5 / 343), Pitch(8.5), 6.0);
    }

    [Fact]
    public void BirdsSingNowAndThenAndNoPhraseComesAgainSoon()
    {
        var train = TestTrains.Train(Straight);
        // Ten phrases of one second, each with its own level.
        var phrases = new SoundClip(Rate, [.. Enumerable.Range(0, 10).SelectMany(i => Enumerable.Range(0, Rate).Select(k => (short)(Math.Sin(2 * Math.PI * (300 + 100 * i) * k / Rate) * 9000)))]);
        var layer = new SoundLayer { Name = "birds", At = SoundPlace.Surroundings, Once = ["a.wav"], Each = 1, Every = [2, 6] };
        var sound = Sound(train, Set(layer, phrases));
        var heard = Run(sound, train, Straight, 200, [0.016])[sound.Emitters.Count - 1];
        var (pitches, begins) = (new List<int>(), new List<double>());
        for (var i = 1; i < heard.Length - Rate; i++)
        {
            if (heard[i] == 0) continue;
            begins.Add((double)i / Rate);
            pitches.Add((int)Math.Round((heard.Skip(i).Take(Rate / 2).Zip(heard.Skip(i + 1)).Count(p => p.First < 0 && p.Second >= 0) * 2 - 300) / 100.0));
            i += (int)(1.2 * Rate);
        }
        Assert.InRange(begins.Count, 200 / 6, 200 / 2);
        Assert.All(begins.Zip(begins.Skip(1)), p => Assert.InRange(p.Second - p.First, 1.9, 6.1));
        for (var i = 1; i < pitches.Count; i++) Assert.NotEqual(pitches[i - 1], pitches[i]);
    }

    [Fact]
    public void TheSoundsOfTheCabAreOnlyThereInside()
    {
        var train = TestTrains.Train(Straight);
        train.SetSpeed(20);
        var layer = new SoundLayer { Name = "air", At = SoundPlace.Cab, Runs = [new() { File = "a.wav" }] };
        var sound = Sound(train, Set(layer, Noise(10)));
        var heard = Run(sound, train, Straight, 6, [0.016], t => new(3, 1, true, InCab: t is > 2 and < 4));
        var cab = heard[sound.Emitters.ToList().FindIndex(e => e.Place == SoundPlace.Cab)];
        double Level(double from, double to) => Math.Sqrt(cab.Skip((int)(from * Rate)).Take((int)((to - from) * Rate)).Average(x => (double)x * x));
        Assert.Equal(0, Level(1, 2));
        Assert.InRange(Level(2.4, 4), 0.1, 0.2);
        Assert.Equal(0, Level(4.4, 6));
    }

    /// <summary>A system that sounds its horn whenever the test says so.</summary>
    private sealed class Warning : ITrainProtection
    {
        public IReadOnlyList<ProtectionLamp> Lamps => [];
        public IReadOnlyList<ProtectionControl> Controls => [];
        public bool Brakes => false;
        public double? SupervisedSpeed => null;
        public ProtectionNotice? Notice => null;
        public bool VigilanceTone => false;
        public bool Horn { get; set; }
        public void Register(VariableRegistry registry) { }
        public void Step(double seconds, double from) { }
    }

    [Fact]
    public void AWarningIsHeardInTheCabAndQuieterFromOutside()
    {
        var warning = new Warning();
        var train = TestTrains.Train(Straight);
        train.Protection = warning;
        var layer = new SoundLayer { Name = "horn", At = SoundPlace.Warnings, Runs = [new() { File = "a.wav" }], Volume = [new() { Input = SoundInput.ProtectionHorn, Points = [[0.3, -60], [0.5, 0]] }] };
        var sound = Sound(train, Set(layer, Noise(10)));
        var heard = Run(sound, train, Straight, 6, [0.016], t =>
        {
            warning.Horn = t is > 1 and < 5;
            return new(3, 1, true, InCab: t < 3);
        })[sound.Emitters.ToList().FindIndex(e => e.Place == SoundPlace.Warnings)];
        double Level(double from, double to) => Math.Sqrt(heard.Skip((int)(from * Rate)).Take((int)((to - from) * Rate)).Average(x => (double)x * x));
        Assert.Equal(0, Level(0, 1));
        Assert.InRange(Level(1.15, 3), 0.1, 0.2); // it has to be there at once
        Assert.InRange(20 * Math.Log10(Level(3.5, 5) / Level(1.15, 3)), -9, -7);
        Assert.InRange(Level(5.9, 6) / Level(3.5, 5), 0, 0.01);
    }

    [Fact]
    public void AVehicleReplacesAWarningWithItsOwn()
    {
        var train = TestTrains.Train(Straight);
        static SoundLayer Layer(string name) => new() { Name = name, At = SoundPlace.Warnings, Runs = [new() { File = "a.wav" }] };
        static int Players(TrainSimulation train, string own) => new TrainSound(Set(Layer("horn"), Noise(10)), [new(train.Leader, "locomotive", Set(Layer(own), Noise(10)))], Rate, 7).Warnings;
        Assert.Equal((1, 2), (Players(train, "horn"), Players(train, "another")));
    }

    // ---- Horn, doors, switches

    private static readonly SoundLayer SwitchOff = new()
    {
        Name = "switch",
        At = SoundPlace.Vehicle,
        Only = ["powered"],
        Once = ["a.wav"],
        When = new(SoundInput.MainSwitch, 0.6, 0.4, Falls: true),
    };

    private static int Peaks(float[] heard) => heard.Count(x => x > 0.05);

    [Fact]
    public void ASwitchIsHeardWhenItFallsAndNotAtTheBeginning()
    {
        foreach (var falls in new[] { true, false })
        {
            var train = Rolling(0, 500, TestTrains.Locomotive, TestTrains.Coach);
            var sound = Sound(train, Set(SwitchOff with { When = SwitchOff.When! with { Falls = falls } }, Click));
            // Only the locomotive has a drive, although both are called coaches here.
            var at = Assert.Single(sound.Emitters.Index(), e => e.Item.Place == SoundPlace.Vehicle).Index;
            Assert.Equal(0, Peaks(Run(sound, train, Straight, 1, [0.016])[at]));
            train.Controls.MainSwitch = false;
            Assert.Equal(falls ? 1 : 0, Peaks(Run(sound, train, Straight, 1, [0.016])[at]));
            train.Controls.MainSwitch = true;
            Assert.Equal(falls ? 0 : 1, Peaks(Run(sound, train, Straight, 1, [0.016])[at]));
        }
    }

    [Fact]
    public void EveryVehicleWithDoorsIsHeardWhenTheyClose()
    {
        var train = Rolling(0, 500, TestTrains.Locomotive, TestTrains.Coach, TestTrains.Coach);
        var sound = Sound(train, Set(new() { Name = "doors", At = SoundPlace.Bogies, Once = ["a.wav"], When = new(SoundInput.DoorsClosing, 0.6, 0.4) }, Click));
        train.Controls.ReleaseDoorsRight = true;
        Assert.Equal(0, Run(sound, train, Straight, 6, [0.016]).Sum(Peaks));
        train.Controls.CloseDoors = true;
        Assert.Equal([0, 0, 1, 1, 1, 1], Run(sound, train, Straight, 6, [0.016]).Take(6).Select(Peaks));
    }

    [Fact]
    public void AHornBeginsWithItsStartEveryTimeAndStopsWhenItIsLetGo()
    {
        // A mark at the beginning of the recording shows that it is heard from there.
        var clip = Noise(5);
        for (var i = 2000; i < 2020; i++) clip.Left[i] = 32000;
        var horn = new SoundLayer
        {
            Name = "horn",
            At = SoundPlace.Front,
            Runs = [new() { File = "a.wav", Start = 0.5, Use = [[0.6, 5]] }],
            Volume = [new() { Input = SoundInput.HornLow, Points = [[0, -60], [1, 0]] }],
        };
        var train = Rolling(0, 500, TestTrains.Locomotive);
        var sound = Sound(train, Set(horn, clip));
        var at = Assert.Single(sound.Emitters.Index(), e => e.Item.Place == SoundPlace.Front).Index;
        Assert.Equal(0, sound.Emitters[at].Behind);
        float[] Heard(bool held, double seconds)
        {
            train.Controls.HornLow = held;
            return Run(sound, train, Straight, seconds, [0.01])[at];
        }
        int Marks(float[] heard) => heard.Count(x => x > 0.5);

        Assert.Equal(0, Heard(false, 1).Max());
        Assert.InRange(Marks(Heard(true, 3)), 5, 25);
        Assert.InRange(Heard(false, 2).Skip(Rate).Max(), 0, 0.001);
        Assert.InRange(Marks(Heard(true, 1)), 5, 25);
    }

    [Fact]
    public void AVehicleCanReplaceAGeneralSound()
    {
        var train = Rolling(0, 500, TestTrains.Locomotive);
        var sound = new TrainSound(Set(SwitchOff, Click), [new(train.Leader, "locomotive", Set(SwitchOff, new(Rate, [20000, 20000, 20000, 20000, 0, 0])))], Rate, 7);
        var at = sound.Emitters.Index().Single(e => e.Item.Place == SoundPlace.Vehicle).Index;
        Run(sound, train, Straight, 1, [0.016]);
        train.Controls.MainSwitch = false;
        Assert.InRange(Peaks(Run(sound, train, Straight, 1, [0.016])[at]), 3, 5);
    }

    [Fact]
    public void EveryWipeIsHeardOnce()
    {
        var train = Rolling(0, 500, TestTrains.Locomotive);
        var sound = Sound(train, Set(new() { Name = "wiper", At = SoundPlace.Cab, Once = ["a.wav"], When = new(SoundInput.WiperFast, 0.6, 0.4) }, Click));
        var at = sound.Emitters.ToList().FindIndex(e => e.Place == SoundPlace.Cab);
        Run(sound, train, Straight, 1, [0.016], _ => new(5, 2, true, true));
        train.Controls.Wiper = WiperMode.Fast;
        Assert.Equal(6, Peaks(Run(sound, train, Straight, 10, [0.016], _ => new(5, 2, true, true))[at]));
    }
}
