using Weltgleis.Core.Braking;
using Weltgleis.Core.Network;
using Weltgleis.Core.Simulation;
using Weltgleis.Core.Terrain;
using Weltgleis.Core.Timetables;
using Weltgleis.Core.Vehicles;

namespace Weltgleis.Core.Tests.Timetables;

public class TimetableTests
{
    private const double Noon = 12 * 3600;

    /// <summary>A straight line to the north: A, B after 3 km, C after 6 km and D after 9 km, and a limit of 100 km/h.</summary>
    private static RouteLine Line(string[]? via = null, double speed = 100 / 3.6, StationData? other = null)
    {
        var nodes = Enumerable.Range(0, 501).Select(i => new NodeData(i + 1, 0, -20 * i)).ToArray();
        return RouteLine.Between(new TrackGraph(new NetworkData
        {
            Format = NetworkData.CurrentFormat,
            Name = "Test",
            Attribution = "",
            OriginLatitude = 0,
            OriginLongitude = 0,
            From = "A",
            To = "D",
            Via = via,
            Nodes = nodes,
            Ways = [new() { Id = 1, Nodes = [.. nodes.Select(n => n.Id)], Electrified = true, SpeedForward = speed, SpeedBackward = speed }],
            Stations = [new(1, "A", 0, -500), new(2, "B", 0, -3500), new(3, "C", 0, -6500), new(4, "D", 0, -9500), .. other is null ? Array.Empty<StationData>() : [other]],
        }));
    }

    /// <summary>A platform beside a track that runs to the north.</summary>
    private static PlatformPiece Platform(double middle, bool right)
    {
        var (near, far) = (right ? 1.7 : -1.7, right ? 6.0 : -6.0);
        PlatformCut Cut(double z) => right
            ? new(new(near, z), new(far, z), 0, 0, true, false)
            : new(new(far, z), new(near, z), 0, 0, false, true);
        return new(new Platform("", "", "", 0.76, 0, 0, [], []), [Cut(-middle + 100), Cut(-middle), Cut(-middle - 100)], [false, false, false]);
    }

    private static TrainSimulation Train(RouteLine line, bool doors = true)
    {
        var coach = TestTrains.Coach with { Doors = doors ? Doors.Usual : null };
        var length = TestTrains.Locomotive.Length + 2 * coach.Length;
        var train = new TrainSimulation([TestTrains.Locomotive, coach, coach], line, line.Origin + length / 2);
        train.Controls.Reverser = 1;
        return train;
    }

    private static (Journey Journey, TrainSimulation Train, RouteLine Line) Begin(StopPattern pattern = StopPattern.Every, string[]? via = null, bool doors = true)
    {
        var line = Line(via);
        var train = Train(line, doors);
        var timetable = new Timetable(line, train, [Platform(3500, right: true), Platform(6500, right: false)], pattern);
        return (new Journey(train, line, timetable, () => 0, Noon), train, line);
    }

    private static void Run(Journey journey, TrainSimulation train, Func<bool> done, double limit = 2000)
    {
        for (var time = 0.0; !done(); time += 0.1)
        {
            if (time > limit) throw new TimeoutException();
            train.Advance(0.1);
            journey.Update(0.1);
        }
    }

    /// <summary>Drives like a careful driver: a little below the limit, and brakes early.</summary>
    private static void DriveTo(Journey journey, TrainSimulation train, double place)
    {
        train.Controls.AfbSpeed = 95 / 3.6;
        (train.Controls.BrakeValve, train.Controls.CombinedLever) = (BrakeValvePosition.Running, 1);
        Run(journey, train, () =>
        {
            var left = place - train.Position;
            train.Controls.AfbSpeed = Math.Clamp(Math.Sqrt(2 * 0.35 * Math.Max(0, left)), 0.6, 95 / 3.6);
            return left < 0.5;
        });
        (train.Controls.AfbSpeed, train.Controls.CombinedLever, train.Controls.DirectBrake) = (0, 0, 1);
        Run(journey, train, () => train.Speed == 0);
    }

    private static void Board(Journey journey, TrainSimulation train, PlatformSides side)
    {
        if (side == PlatformSides.Left) train.Controls.ReleaseDoorsLeft = true;
        else train.Controls.ReleaseDoorsRight = true;
        Run(journey, train, () => journey.Task is JourneyTask.Wait or JourneyTask.Depart or JourneyTask.Finished);
        train.Controls.ReleaseDoorsLeft = train.Controls.ReleaseDoorsRight = false;
        Run(journey, train, () => train.DoorsLocked && journey.Task is JourneyTask.Depart or JourneyTask.Finished);
        train.Controls.DirectBrake = 0;
    }

    // ---- Running times

    [Fact]
    public void RunningTimeMatchesTheSimulation()
    {
        // Full power, and braking with 0.5 m/s² at the end: what the formula assumes.
        var line = Line(speed: 200 / 3.6);
        var train = Train(line);
        var from = train.Position;
        var planned = RunningTime.Between(line, line.SpeedLimitAt, train, from, from + 3000);
        train.Controls.CombinedLever = 1;
        var time = train.RunUntil(() => train.Speed * train.Speed / (2 * 0.5) >= from + 3000 - train.Position);
        time += train.Speed / 0.5;
        Assert.InRange(planned, time * 0.9, time * 1.05);
    }

    [Fact]
    public void RunningTimeKeepsToTheLimit()
    {
        var line = Line();
        var train = Train(line);
        var slow = RunningTime.Between(line, _ => 50 / 3.6, train, train.Position, train.Position + 5000);
        Assert.InRange(slow, 5000 / (50 / 3.6), 5000 / (50 / 3.6) + 60);
        Assert.True(slow > RunningTime.Between(line, _ => 100 / 3.6, train, train.Position, train.Position + 5000));
    }

    [Fact]
    public void AHigherLimitCountsOnlyForTheWholeTrain()
    {
        var line = Line();
        var train = Train(line);
        double At(double raise) => RunningTime.Between(line, p => p < raise ? 40 / 3.6 : 100 / 3.6, train, train.Position, train.Position + 5000);
        // As if the slow part was longer by the length of the train.
        Assert.True(At(2000) > At(2000 - train.Length / 2));
    }

    [Fact]
    public void ATrainWithoutPowerStillGetsATime() =>
        Assert.InRange(RunningTime.Between(Line(), _ => 0, TestTrains.Train(Line(), TestTrains.Coach), 300, 1300), 30, 400);

    // ---- Platforms

    [Theory]
    [InlineData(true, PlatformSides.Right)]
    [InlineData(false, PlatformSides.Left)]
    public void PlatformsAreFoundOnTheirSide(bool right, PlatformSides side)
    {
        var line = Line();
        var place = line.Stations.First(s => s.Name == "B").Distance;
        var found = PlatformFinder.Near([Platform(3500, right)], line, place)!.Value;
        Assert.Equal(side, found.Sides);
        Assert.InRange(found.Middle, place - 15, place + 15);
        Assert.InRange(found.To - found.From, 170, 220);
    }

    [Fact]
    public void APlatformAtAnotherTrackDoesNotCount()
    {
        var line = Line();
        var beside = Platform(3500, right: true) with { Cuts = [.. Platform(3500, right: true).Cuts.Select(c => c with { Left = c.Left + new Point(4, 0), Right = c.Right + new Point(4, 0) })] };
        Assert.Null(PlatformFinder.Near([beside], line, line.Stations.First(s => s.Name == "B").Distance));
    }

    // ---- The plan

    [Theory]
    [InlineData(StopPattern.Every, null, "A B C D")]
    [InlineData(StopPattern.Chosen, null, "A D")]
    [InlineData(StopPattern.Chosen, "C", "A C D")]
    public void StopsFollowThePattern(StopPattern pattern, string? via, string stops)
    {
        var (journey, _, _) = Begin(pattern, via is null ? null : [via]);
        Assert.Equal(stops, string.Join(' ', journey.Calls.Select(c => c.Plan.Name)));
    }

    [Fact]
    public void AStationWithoutAPlatformIsPassed()
    {
        var line = Line();
        var train = Train(line);
        var stops = new Timetable(line, train, [Platform(6500, right: true)], StopPattern.Every).Ahead(train.Position, Noon);
        Assert.Equal(["C", "D"], stops.Select(s => s.Name));
    }

    [Theory]
    [InlineData(3450, "B")]
    [InlineData(3540, "B")]
    public void APlaceWithTwoNamesIsOneStop(double beside, string name)
    {
        var line = Line(other: new StationData(5, "Old name of B", 0, -beside));
        var train = Train(line);
        var stops = new Timetable(line, train, [Platform(3500, right: true)], StopPattern.Every).Ahead(train.Position, Noon);
        Assert.Equal([name, "D"], stops.Select(s => s.Name));
    }

    [Fact]
    public void TimesAreFullMinutesInOrder()
    {
        var (journey, _, _) = Begin();
        var times = journey.Calls.SelectMany(c => new[] { c.Plan.Arrival, c.Plan.Departure }).OfType<double>().ToList();
        Assert.Equal(6, times.Count);
        Assert.All(times, t => Assert.Equal(0, t % 60));
        Assert.Equal(times.Order(), times);
        Assert.InRange(times[0], Noon + 60, Noon + 120);
        Assert.Null(journey.Calls[0].Plan.Arrival);
        Assert.Null(journey.Calls[^1].Plan.Departure);
    }

    // ---- The drive

    [Fact]
    public void ACarefulDriverIsOnTimeAndLosesNoPoints()
    {
        var (journey, train, _) = Begin();
        var finished = 0;
        journey.Finished += () => finished++;
        Assert.Equal(JourneyTask.Wait, journey.Task);
        Run(journey, train, () => journey.Task == JourneyTask.Depart);
        foreach (var call in journey.Calls.Skip(1))
        {
            DriveTo(journey, train, call.Plan.Place);
            Assert.Same(call, journey.Here);
            Assert.Equal(JourneyTask.OpenDoors, journey.Task);
            Board(journey, train, call.Plan.Sides == PlatformSides.Left ? PlatformSides.Left : PlatformSides.Right);
        }
        Assert.Empty(journey.Faults());
        Assert.Equal((Journey.FullPoints, 1, JourneyTask.Finished), (journey.Points, finished, journey.Task));
        Assert.All(journey.Calls.Skip(1), c => Assert.InRange(c.Error, -2, 5));
    }

    [Fact]
    public void LeavingEarlyAndWithoutPassengersCosts()
    {
        var (journey, train, _) = Begin();
        DriveTo(journey, train, journey.Calls[1].Plan.Place);
        train.Controls.DirectBrake = 0;
        DriveTo(journey, train, journey.Calls[1].Plan.Place + 200);
        Assert.Equal(["A: left too early", "B: left too early", "B: left before everybody had got on"], journey.Faults().Select(f => f.Text));
        Assert.Equal("C", journey.Next!.Plan.Name);
    }

    [Fact]
    public void RunningPastAStopSkipsIt()
    {
        var (journey, train, _) = Begin();
        Run(journey, train, () => journey.Task == JourneyTask.Depart);
        DriveTo(journey, train, journey.Calls[1].Plan.Place + 100);
        Assert.True(journey.Calls[1].IsSkipped);
        Assert.Equal(("C", JourneyTask.Drive), (journey.Next!.Plan.Name, journey.Task));
        Assert.Contains(journey.Faults(), f => f.Text == "B: did not stop");
    }

    [Fact]
    public void RunningPastTheLastStopEndsTheDrive()
    {
        var (journey, train, _) = Begin(StopPattern.Chosen);
        Run(journey, train, () => journey.Task == JourneyTask.Depart);
        DriveTo(journey, train, journey.Calls[1].Plan.Place + 100);
        Assert.True(journey.IsFinished && journey.Calls[1].IsSkipped);
    }

    [Fact]
    public void MovingUpAtAStopIsNoDeparture()
    {
        var (journey, train, _) = Begin();
        Run(journey, train, () => journey.Task == JourneyTask.Depart);
        var place = journey.Calls[1].Plan.Place;
        DriveTo(journey, train, place - 40);
        Assert.InRange(journey.Here!.Error, -41, -35);
        train.Controls.DirectBrake = 0;
        DriveTo(journey, train, place);
        Assert.Equal("B", journey.Here!.Plan.Name);
        Assert.InRange(journey.Here.Error, -2, 10);
        Assert.Null(journey.Here.Departure);
    }

    [Fact]
    public void TheWrongSideCostsAndLetsNobodyOn()
    {
        var (journey, train, _) = Begin();
        Run(journey, train, () => journey.Task == JourneyTask.Depart);
        DriveTo(journey, train, journey.Calls[1].Plan.Place);
        train.Controls.ReleaseDoorsLeft = true;
        Run(journey, train, () => train.Vehicles.Any(v => v.DoorsLeft is { Position: 1 }));
        Assert.Equal(JourneyTask.OpenDoors, journey.Task);
        Assert.Contains(journey.Faults(), f => f.Text == "B: doors opened on the wrong side");
    }

    [Fact]
    public void WaitingTooLongIsADelay()
    {
        var (journey, train, _) = Begin();
        var departure = journey.Calls[0].Plan.Departure!.Value;
        Run(journey, train, () => journey.Now >= departure + 300);
        Assert.InRange(journey.Delay, 299, 301);
        DriveTo(journey, train, journey.Calls[1].Plan.Place);
        Assert.Contains(journey.Faults(), f => f.Text.StartsWith("B:") && f.Text.EndsWith("min late") && f.Points >= 6);
    }

    [Fact]
    public void SpeedingCostsPoints()
    {
        var (journey, train, _) = Begin();
        Run(journey, train, () => journey.Task == JourneyTask.Depart);
        train.SetSpeed(120 / 3.6);
        for (var i = 0; i < 100; i++)
        {
            train.SetSpeed(120 / 3.6);
            train.Advance(0.1);
            journey.Update(0.1);
        }
        var fault = Assert.Single(journey.Faults());
        Assert.Equal(("Too fast for 10 s, by up to 20 km/h", 2), (fault.Text, fault.Points));
    }

    [Fact]
    public void ANewDestinationKeepsWhatHasHappened()
    {
        var (journey, train, line) = Begin();
        Run(journey, train, () => journey.Task == JourneyTask.Depart);
        DriveTo(journey, train, journey.Calls[1].Plan.Place);
        var point = Enumerable.Range(0, line.Points.Count).MinBy(i => Math.Abs(line.DistanceOf(i) - line.Stations.First(s => s.Name == "C").Distance));
        Assert.True(line.TrySetDestination(line.Points[point], train.Position));
        Assert.Equal(["A", "B", "C"], journey.Calls.Select(c => c.Plan.Name));
        Assert.NotNull(journey.Calls[1].Arrival);
        Assert.Null(journey.Calls[2].Plan.Departure);
        Assert.True(journey.Calls[2].Plan.Arrival > journey.Calls[1].Plan.Departure);
    }

    [Fact]
    public void AfterMidnightTheClockBeginsAgain()
    {
        var line = Line();
        var train = Train(line);
        var journey = new Journey(train, line, new Timetable(line, train, [], StopPattern.Chosen), () => 0, 24 * 3600 - 30);
        var registry = new Core.Variables.VariableRegistry();
        TimetableVariables.Register(registry, () => journey);
        Assert.InRange(registry["timetable.here.departure"].Value, 0, 120);
        Assert.Equal("D", registry["timetable.next.name"].Text);
    }

    [Theory]
    [InlineData(-20, 0)]
    [InlineData(59, 0)]
    [InlineData(60, 1)]
    [InlineData(200, 3)]
    public void DelaysCountFullMinutes(double seconds, int minutes) => Assert.Equal(minutes, Journey.Minutes(seconds));
}
