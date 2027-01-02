using Weltgleis.Core.Braking;
using Weltgleis.Core.Network;
using Weltgleis.Core.Simulation;
using Weltgleis.Core.Units;

namespace Weltgleis.Core.Timetables;

/// <summary>What the driver has to do for the timetable now. The numbers are part of the API.</summary>
public enum JourneyTask
{
    None = 0,
    /// <summary>On the way to the next stop.</summary>
    Drive = 1,
    /// <summary>At a stop with the doors closed, and nobody has got on or off yet.</summary>
    OpenDoors = 2,
    /// <summary>People get on and off.</summary>
    Board = 3,
    /// <summary>Everything is done, but it is too early.</summary>
    Wait = 4,
    Depart = 5,
    /// <summary>At the last stop.</summary>
    Finished = 6,
}

/// <summary>A planned stop and what became of it.</summary>
public sealed class Call(PlannedStop plan)
{
    public PlannedStop Plan { get; internal set; } = plan;
    public double? Arrival { get; internal set; }
    public double? Departure { get; internal set; }
    /// <summary>How far past the right place the train stood, in metres. Negative if it was too short.</summary>
    public double Error { get; internal set; }
    public bool IsSkipped { get; internal set; }
    /// <summary>Seconds for which a door at the platform has been open.</summary>
    internal double Boarded;
    internal bool IsWrongSide;

    /// <summary>Seconds after the plan, negative if before it. Null before the train has been there.</summary>
    public double? Delay => Arrival - Plan.Arrival;
}

/// <summary>Something that costs points.</summary>
public sealed record Fault(string Text, int Points);

/// <summary>Follows a train along its timetable and remembers what the driver did well and badly.</summary>
public sealed class Journey
{
    public const int FullPoints = 100;

    private const double Window = 60;          // m before and behind the right place that still count as being at the stop
    private const double Boarding = 15;        // s until everybody has got on and off (estimate)
    private const double Standing = 2;         // s at the last stop, for a train without doors
    private const double SpeedMargin = 3 / 3.6; // m/s above the limit that are not counted, as on the display

    // What mistakes cost. These are rules of the game, not of a railway.
    private const int PerLateMinute = 2, MostPerStop = 10, EarlyPoints = 10, SkippedPoints = 20, WrongSidePoints = 10, PerTenMetres = 1, MostForPlace = 5;
    private const int ForcedBrakePoints = 10, EmergencyPoints = 5, SignalPoints = 25, MostForSpeed = 30;
    private const double SpeedingPerPoint = 5; // s

    private readonly TrainSimulation _train;
    private readonly RouteLine _line;
    private readonly Timetable _timetable;
    private readonly Func<int> _passedAtStop;
    private readonly List<Call> _calls = [];
    private int _next;              // the call at which the train is, or the one ahead
    private double? _left;          // when it last began to move at a stop
    private double _speeding, _worstSpeeding, _stood;
    private int _forcedBrakes, _emergencies;
    private bool _wasForced, _wasEmergency;

    /// <param name="passedAtStop">How many signals have been passed at stop.</param>
    public Journey(TrainSimulation train, RouteLine line, Timetable timetable, Func<int> passedAtStop, double now)
    {
        (_train, _line, _timetable, _passedAtStop, Now) = (train, line, timetable, passedAtStop, now);
        var begin = new Call(timetable.Begin(now)) { Arrival = now, Boarded = Boarding };
        _calls.Add(begin);
        AddRest(begin.Plan.Place, begin.Plan.Departure!.Value);
        line.Changed += Replan;
    }

    /// <summary>Seconds since midnight of the day on which the drive began.</summary>
    public double Now { get; private set; }
    public IReadOnlyList<Call> Calls => _calls;
    /// <summary>Raised once when the train has reached its last stop.</summary>
    public event Action? Finished;
    public bool IsFinished { get; private set; }

    public bool IsAtStop { get; private set; } = true;
    /// <summary>The stop at which the train is, or null on the way.</summary>
    public Call? Here => IsAtStop ? _calls[_next] : null;
    /// <summary>The stop ahead, or null at the last one.</summary>
    public Call? Next => IsAtStop ? _calls.ElementAtOrDefault(_next + 1) : _calls[_next];

    public JourneyTask Task
    {
        get
        {
            if (IsFinished) return JourneyTask.Finished;
            if (Here is not { } here) return JourneyTask.Drive;
            if (_train.HasDoors && here.Boarded < Boarding) return here.Boarded > 0 ? JourneyTask.Board : JourneyTask.OpenDoors;
            return Now >= here.Plan.Departure ? JourneyTask.Depart : JourneyTask.Wait;
        }
    }

    /// <summary>Seconds behind the timetable. Never negative: a train that is early waits.</summary>
    public double Delay
    {
        get
        {
            if (IsFinished) return Math.Max(0, _calls[^1].Delay ?? 0);
            if (Here is { } here) return Math.Max(0, Now - here.Plan.Departure ?? 0);
            // What was missing at the last stop counts until the next one shows what has been made up.
            var last = _calls[_next - 1];
            return Math.Max(0, Math.Max(last.Departure - last.Plan.Departure ?? 0, Now - _calls[_next].Plan.Arrival ?? 0));
        }
    }

    /// <summary>Once after each step of the simulation.</summary>
    public void Update(double seconds)
    {
        Now += seconds;
        Watch(seconds);
        var call = _calls[_next];
        var error = _train.Position - call.Plan.Place;
        var isStanding = Math.Abs(_train.Speed) < 0.01;
        // On the way, a place counts only once the train has come to a stand there.
        if (!IsAtStop)
        {
            if (error > Window) Skip(call, isStanding);
            else if (isStanding && error >= -Window) Arrive(call, error);
            return;
        }

        if (isStanding)
        {
            _left = null;
            // Whoever moves up a little is judged by where the train stands in the end.
            if (_next > 0 && Math.Abs(error) <= Window) call.Error = error;
            _stood += seconds;
            Board(call, seconds);
            if (_next == _calls.Count - 1 && !IsFinished && (_train.HasDoors ? call.Boarded > 0 : _stood > Standing)) Finish();
            return;
        }
        _left ??= Now;
        if (error <= Window || IsFinished || _next == _calls.Count - 1) return;
        call.Departure = _left;
        IsAtStop = false;
        _next++;
    }

    private void Arrive(Call call, double error)
    {
        (call.Arrival, call.Error, call.IsSkipped, IsAtStop, _left, _stood) = (Now, error, false, true, null, 0);
    }

    /// <summary>The train has run past a stop. At the last one it may still come back.</summary>
    private void Skip(Call call, bool isStanding)
    {
        call.IsSkipped = true;
        if (_next < _calls.Count - 1) _next++;
        else if (isStanding && !IsFinished) Finish();
    }

    private void Board(Call call, double seconds)
    {
        var (left, right) = (_train.Vehicles.Any(v => v.DoorsLeft is { Position: > 0 }), _train.Vehicles.Any(v => v.DoorsRight is { Position: > 0 }));
        var open = (left ? PlatformSides.Left : 0) | (right ? PlatformSides.Right : 0);
        if (open == PlatformSides.None) return;
        // Where the map has no platform, any side will do.
        var sides = call.Plan.Sides == PlatformSides.None ? PlatformSides.Both : call.Plan.Sides;
        if ((open & ~sides) != 0) call.IsWrongSide = true;
        if ((open & sides) != 0) call.Boarded += seconds;
    }

    private void Finish()
    {
        IsFinished = true;
        Finished?.Invoke();
    }

    /// <summary>Counts what should not happen on the way.</summary>
    private void Watch(double seconds)
    {
        if (IsFinished) return;
        var (limit, speed) = (_line.SpeedLimitAt(_train.Position), Math.Abs(_train.Speed));
        if (limit > 0 && speed > limit + SpeedMargin)
        {
            _speeding += seconds;
            _worstSpeeding = Math.Max(_worstSpeeding, speed - limit);
        }
        var isForced = _train.Protection?.Brakes == true;
        if (isForced && !_wasForced) _forcedBrakes++;
        _wasForced = isForced;
        var isEmergency = _train.Controls.BrakeValve == BrakeValvePosition.Emergency && speed > TrainSimulation.DoorSpeed;
        if (isEmergency && !_wasEmergency) _emergencies++;
        _wasEmergency = isEmergency;
    }

    // ---- When the destination changes

    private void Replan()
    {
        if (IsAtStop)
        {
            _calls.RemoveRange(_next + 1, _calls.Count - _next - 1);
            var here = _calls[_next];
            var departure = Math.Max(here.Plan.Departure ?? 0, Timetable.NextMinute(Now));
            if (here.Plan.Departure != departure) here.Plan = here.Plan with { Departure = departure };
            AddRest(_train.Position, departure);
            // The new destination is right here.
            if (_next == _calls.Count - 1) here.Plan = here.Plan with { Departure = null };
            else IsFinished = false;
            return;
        }
        _calls.RemoveRange(_next, _calls.Count - _next);
        AddRest(_train.Position, Now);
        if (_next < _calls.Count) return;
        // It has been passed already, so the drive ends where the train comes to a stand.
        _calls.Add(new Call(new(_line.StationNear(_line.Destination), _line.Destination + _train.Length / 2, Timetable.NextMinute(Now), null, PlatformSides.None)));
    }

    private void AddRest(double from, double departure) => _calls.AddRange(_timetable.Ahead(from, departure).Select(stop => new Call(stop)));

    // ---- In the end

    /// <summary>What cost points so far.</summary>
    public IReadOnlyList<Fault> Faults()
    {
        var faults = new List<Fault>();
        void Add(string text, int points)
        {
            if (points > 0) faults.Add(new(text, points));
        }
        foreach (var call in _calls)
        {
            if (call.IsSkipped)
            {
                Add($"{call.Plan.Name}: did not stop", SkippedPoints);
                continue;
            }
            if (call.Delay is { } delay && Minutes(delay) is > 0 and var late) Add($"{call.Plan.Name}: {late} min late", Math.Min(MostPerStop, late * PerLateMinute));
            if (call.Departure < call.Plan.Departure) Add($"{call.Plan.Name}: left too early", EarlyPoints);
            if (call.Departure is not null && _train.HasDoors && call.Boarded < Boarding) Add($"{call.Plan.Name}: left before everybody had got on", EarlyPoints);
            if (Math.Abs(call.Error) >= 10) Add($"{call.Plan.Name}: stopped {Math.Abs(call.Error):0} m too {(call.Error > 0 ? "far" : "short")}", Math.Min(MostForPlace, (int)(Math.Abs(call.Error) / 10) * PerTenMetres));
            if (call.IsWrongSide) Add($"{call.Plan.Name}: doors opened on the wrong side", WrongSidePoints);
        }
        Add($"Too fast for {_speeding:0} s, by up to {SpeedConversion.ToKilometresPerHour(_worstSpeeding):0} km/h", Math.Min(MostForSpeed, (int)Math.Ceiling(_speeding / SpeedingPerPoint - 0.2)));
        Add($"Stopped by the train protection{Times(_forcedBrakes)}", _forcedBrakes * ForcedBrakePoints);
        Add($"Emergency brake{Times(_emergencies)}", _emergencies * EmergencyPoints);
        Add($"Signal passed at stop{Times(_passedAtStop())}", _passedAtStop() * SignalPoints);
        return faults;

        static string Times(int count) => count > 1 ? $", {count} times" : "";
    }

    public int Points => Math.Max(0, FullPoints - Faults().Sum(f => f.Points));

    /// <summary>A delay in minutes as railways count it: only full ones.</summary>
    public static int Minutes(double delay) => (int)Math.Floor(Math.Max(0, delay) / 60);
}
