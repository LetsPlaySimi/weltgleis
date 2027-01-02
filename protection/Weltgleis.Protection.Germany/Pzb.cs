using Weltgleis.Core.Protection;
using static Weltgleis.Core.Units.SpeedConversion;

namespace Weltgleis.Protection.Germany;

/// <summary>The train types of the PZB 90: O (obere), M (mittlere), U (untere). Trains that brake better may go faster past signals.</summary>
public enum PzbType { U, M, O }

/// <summary>The three kinds of track magnets, named after their frequency.</summary>
public enum Magnet { Hz500, Hz1000, Hz2000 }

/// <summary>Why the PZB brakes.</summary>
public enum PzbBraking { None, NotAcknowledged, TooFast, ReleasedTooEarly, PassedStop, TopSpeed }

/// <summary>
/// The PZB 90 in a cab: reacts to track magnets, watches the speed after them and stops the train if the driver does not do what the
/// signals ask. All numbers come from the public rule book of DB InfraGO (Ril 483.0101), see docs/train-protection.md.
/// </summary>
public sealed class Pzb
{
    /// <summary>What differs between the types, in km/h: the falling limits after the magnets and where they end.</summary>
    private sealed record Limits(double Top, double Final, double FinalAfter, (double From, double To) Hz500,
        double SlowAtHz500, double RestrictedAtHz500);

    private static readonly Dictionary<PzbType, Limits> Table = new()
    {
        [PzbType.O] = new(165, 85, 23, (65, 45), 30, 45),
        [PzbType.M] = new(125, 70, 29, (50, 35), 10, 25),
        [PzbType.U] = new(105, 55, 38, (40, 25), 10, 25),
    };

    private const double Hz1000Length = 1250, Hz1000Firm = 700, StartLength = 550;       // m
    private const double Hz500Length = 250, Hz500ShortLength = 200, Hz500ShortUpTo = 100; // m
    private const double Hz500Fall = 153;    // m over which the limits after a 500 Hz magnet fall
    private const double FallsAfter = 2.5;   // s, until then the limit after a 1000 Hz magnet stays
    private const double TimeToAcknowledge = 4, SlowTime = 15, StopTime = 15, EndTone = 1, LampGap = 0.5; // s
    private const double TopSpeedTime = 7;   // s above the top speed until the brake comes
    private const double ShortestBraking = 3; // s, depends on the make; estimate
    private const double MoreTopSpeed = 5;    // km/h over the top limit that count as "even faster"; estimate
    private const double Blink = 1;           // s from one flash to the next; estimate
    private const double Restricted = 45, Slow = 10, Releasable = 30, ShowStartAbove = 5; // km/h
    private const double Standing = 0.1;      // km/h

    /// <summary>What a 1000 Hz magnet started. It stays in the background for 1250 m, whatever happens to it.</summary>
    private sealed class Approach
    {
        public double Distance, Time, SlowFor;
        public bool Constant, Acknowledged, Restricted, Released, WasFast;
    }

    private sealed class Close
    {
        public double Distance, SlowFor, Length = Hz500Length;
        public bool Restricted;
    }

    private sealed class Start
    {
        public double Distance;
        public bool Released;
    }

    private readonly Limits _limits;
    private readonly double _top;
    private readonly List<Approach> _approaches = [];
    private Close? _close;
    private Start? _start;
    private bool _active, _passing;
    private double _speed; // km/h
    private double _clock, _endTone, _lampGap, _overTop;
    private double _brakedFor, _below30, _brakedAt;
    private bool _mustStop, _again;
    private bool _wasAcknowledge, _releaseUsed, _releasing;

    /// <param name="vehicleSpeed">What the train is built for in m/s, or 0 if unknown.</param>
    public Pzb(PzbType type, double vehicleSpeed)
    {
        (Type, _limits) = (type, Table[type]);
        var vehicle = ToKilometresPerHour(vehicleSpeed);
        // The top limit of a type is 5 km/h above its top speed as well.
        _top = vehicle > 0 ? Math.Min(vehicle + 5, _limits.Top) : _limits.Top;
    }

    /// <summary>The type after the braked weight percentage, as the rule book sorts them. Position G always means U.</summary>
    public static PzbType TypeOf(double brakedWeightPercentage, bool slowBrake) => slowBrake ? PzbType.U : Math.Floor(brakedWeightPercentage) switch
    {
        >= 111 => PzbType.O,
        >= 66 => PzbType.M,
        _ => PzbType.U,
    };

    public PzbType Type { get; }
    /// <summary>The three buttons: Wachsam, Frei, Befehl. True while they are pressed.</summary>
    public bool Acknowledge { get; set; }
    public bool Release { get; set; }
    public bool Override { get; set; }

    public PzbBraking Braking { get; private set; }

    /// <summary>The limit in m/s that a magnet or the start of the journey sets now, or null.</summary>
    public double? SupervisedSpeed => Watched is { } limit ? ToMetresPerSecond(limit) : null;
    /// <summary>The limit in m/s without any magnet.</summary>
    public double TopSpeed => ToMetresPerSecond(_top);

    private double? Watched
    {
        get
        {
            double? limit = _close is { } close ? LimitOf(close)
                : StartCounts ? Restricted
                : Leading is { } approach ? LimitOf(approach)
                : null;
            return _passing ? Math.Min(limit ?? Restricted, Restricted) : limit;
        }
    }

    private bool StartCounts => _start is { Released: false };

    /// <summary>
    /// Of several 1000 Hz magnets one counts: a restricted one until its end, then one that is less than 700 m ago, then the last one.
    /// </summary>
    private Approach? Leading => _approaches.Find(a => a is { Restricted: true, Released: false })
        ?? _approaches.Find(a => a is { Released: false, Distance: < Hz1000Firm })
        ?? _approaches.FindLast(a => !a.Released);

    private double LimitOf(Approach approach) =>
        approach.Restricted ? Restricted
        : approach.Constant || approach.Distance >= Hz1000Firm ? _limits.Final
        : Between(_limits.Top, _limits.Final, (approach.Time - FallsAfter) / (_limits.FinalAfter - FallsAfter));

    private double LimitOf(Close close) => close.Restricted
        ? Between(_limits.RestrictedAtHz500, 25, close.Distance / Hz500Fall)
        : Between(_limits.Hz500.From, _limits.Hz500.To, close.Distance / Hz500Fall);

    private static double Between(double from, double to, double part) => double.Lerp(from, to, Math.Clamp(part, 0, 1));

    /// <param name="distance">What the train went forwards since the last step, in m.</param>
    /// <param name="speed">In m/s.</param>
    /// <param name="active">Whether the cab is on and the direction is forwards.</param>
    public void Step(double seconds, double distance, double speed, bool active)
    {
        _speed = ToKilometresPerHour(Math.Abs(speed));
        _clock += seconds;
        _endTone -= seconds;
        _lampGap -= seconds;
        if (active != _active)
        {
            _active = active;
            _start = active ? new() : null;
            _approaches.Clear();
            _close = null;
        }
        if (!Override) _passing = false;
        if (!Release) _releaseUsed = _releasing = false;
        StepBrake(seconds);
        StepApproaches(seconds, distance);
        StepClose(seconds, distance);
        if (_start is { } start && (start.Distance += distance) >= StartLength) _start = null;
        if (Release && !_releaseUsed && Braking == PzbBraking.None) LetGo();
        if (_active) CheckSpeed(seconds);
        _wasAcknowledge = Acknowledge;
    }

    /// <summary>The front of the train is over a magnet that is switched on.</summary>
    public void Pass(Magnet magnet)
    {
        if (!_active) return;
        switch (magnet)
        {
            case Magnet.Hz1000:
                // The falling limit belongs to a magnet on its own. After another one, the train should be slow already.
                _approaches.Add(new() { Constant = _start is not null || _approaches.Count > 0, WasFast = _speed > Slow });
                break;
            case Magnet.Hz500 when _close is null:
                // Nobody should have let go of an announced stop with the signal still at stop.
                var tooEarly = _approaches.Count > 0 ? _approaches[^1].Released : _start is { Released: true };
                var restricted = tooEarly || StartCounts || Leading is { Restricted: true };
                _close = new() { Restricted = restricted, Length = restricted ? Hz500ShortLength : Hz500Length };
                if (tooEarly) Brake(PzbBraking.ReleasedTooEarly);
                break;
            case Magnet.Hz2000 when Override: _passing = true; break;
            case Magnet.Hz2000: Brake(PzbBraking.PassedStop); break;
        }
    }

    private void Brake(PzbBraking why)
    {
        if (Braking is not (PzbBraking.None or PzbBraking.TopSpeed)) return;
        Braking = why;
        _brakedAt = why == PzbBraking.TopSpeed ? _top : Watched ?? 0;
        _brakedFor = _below30 = 0;
        _mustStop = _again = false;
    }

    private void StepBrake(double seconds)
    {
        if (Braking != PzbBraking.None || _mustStop)
        {
            _brakedFor += seconds;
            if (_speed < Releasable) _below30 += seconds;
        }
        switch (Braking)
        {
            case PzbBraking.None when _mustStop && _speed < Standing:
                _mustStop = false;
                break;
            case PzbBraking.None when _mustStop && _below30 >= StopTime:
                // Let go of while rolling, but the train did not stop.
                Braking = PzbBraking.TooFast;
                (_mustStop, _again) = (false, true);
                break;
            case PzbBraking.TopSpeed when _speed < _top:
                Braking = PzbBraking.None;
                _overTop = 0;
                break;
            case PzbBraking.None or PzbBraking.TopSpeed: break;
            case var _ when Release && !_releaseUsed && _brakedFor >= ShortestBraking && _speed <= ReleasableNow:
                Braking = PzbBraking.None;
                _mustStop = _speed >= Standing;
                _releaseUsed = true; // the same press does not let go of anything else
                break;
        }
    }

    private double ReleasableNow => _again ? Standing : Releasable;

    private void StepApproaches(double seconds, double distance)
    {
        if (Acknowledge && !_wasAcknowledge && _approaches.Exists(a => !a.Acknowledged))
        {
            if (Yellow) _lampGap = LampGap;
            foreach (var approach in _approaches) approach.Acknowledged = true;
        }
        var leading = _close is null && !StartCounts ? Leading : null;
        foreach (var approach in _approaches)
        {
            approach.Distance += distance;
            approach.Time += seconds;
            approach.WasFast |= _speed > Slow;
            approach.SlowFor = approach == leading && approach.WasFast && _speed < Slow ? approach.SlowFor + seconds : 0;
            if (approach.SlowFor >= SlowTime) approach.Restricted = true;
        }
        if (_approaches.Exists(a => !a.Acknowledged && a.Time >= TimeToAcknowledge))
        {
            foreach (var approach in _approaches) approach.Acknowledged = true;
            Restrict();
            Brake(PzbBraking.NotAcknowledged);
        }
        _approaches.RemoveAll(a => a.Distance >= Hz1000Length);
    }

    private void Restrict()
    {
        foreach (var approach in _approaches) approach.Restricted |= !approach.Released;
    }

    private void StepClose(double seconds, double distance)
    {
        if (_close is not { } close) return;
        close.Distance += distance;
        if (!close.Restricted)
        {
            var slow = Between(_limits.SlowAtHz500, Slow, close.Distance / Hz500Fall);
            close.SlowFor = _speed < slow ? close.SlowFor + seconds : 0;
            if (close.SlowFor >= SlowTime)
            {
                close.Restricted = true;
                if (close.Distance <= Hz500ShortUpTo) close.Length = Hz500ShortLength;
                Restrict();
            }
        }
        if (close.Distance < close.Length) return;
        if (close.Restricted) _endTone = EndTone;
        _close = null;
    }

    private bool CanLetGo => _active && _close is null && _approaches.TrueForAll(a => a.Distance > Hz1000Firm)
        && (StartCounts || _approaches.Exists(a => !a.Released));

    private void LetGo()
    {
        _releaseUsed = true;
        if (!CanLetGo) return;
        _releasing = true;
        if (_start is not null) _start.Released = true;
        foreach (var approach in _approaches) approach.Released = true;
    }

    private void CheckSpeed(double seconds)
    {
        if (_speed > Watched) Brake(PzbBraking.TooFast);
        if (Braking != PzbBraking.None) return;
        _overTop = _speed > _top ? _overTop + seconds : 0;
        if (_overTop >= TopSpeedTime || _speed > _top + MoreTopSpeed) Brake(PzbBraking.TopSpeed);
    }

    /// <summary>The horn sounds while a button is pressed, as an answer, and all the time while the PZB brakes.</summary>
    public bool Horn => Braking != PzbBraking.None || _endTone > 0 || _releasing || _active && (Acknowledge || Override) || TooFastWarning && Flash;
    public bool TooFastWarning => _overTop > 0 && Braking == PzbBraking.None;

    private bool Flash => _clock % Blink < Blink / 2;
    private bool Yellow => _close is null && _lampGap <= 0 && _approaches.Exists(a => a is { Acknowledged: true, Released: false, Distance: <= Hz1000Firm });

    public bool Lamp1000 => Braking != PzbBraking.None ? Flash : Yellow;
    public bool Lamp500 => Braking != PzbBraking.None ? Flash : _close is not null;
    public bool LampOverride => _passing && Braking == PzbBraking.None;

    /// <summary>The blue lamp of a type: 55 for U, 70 for M, 85 for O.</summary>
    public bool LampOf(PzbType type)
    {
        if (!_active || Braking != PzbBraking.None) return false;
        var restricted = _close?.Restricted ?? (StartCounts ? _speed > ShowStartAbove : Leading is { Restricted: true });
        if (restricted) return type == PzbType.M && Flash || type == PzbType.O && !Flash;
        if (type != Type) return false;
        return _close is not null || StartCounts || Leading is not { Acknowledged: true } || Flash;
    }

    public ProtectionNotice? Notice => Braking != PzbBraking.None ? BrakingNotice : !_active ? null
        : _approaches.Exists(a => !a.Acknowledged) ? new("A signal announces a stop or a low speed.", "", ProtectionAction.Acknowledge, true)
        : TooFastWarning ? new($"Too fast: this train may run at most {_top - 5:0} km/h.", "Slow down.", null, true)
        : Watched is { } limit && _speed > limit - 3 && _speed > Slow ? new($"The PZB allows at most {limit:0} km/h here.", "Slow down.", null, true)
        : !CanLetGo ? null
        : StartCounts ? new($"Start of the journey: at most {Restricted:0} km/h for the first {StartLength:0} m.", "If the signal allows more:", ProtectionAction.Release)
        : new($"Still at most {Watched:0} km/h because of the last signal.", "If the next one allows more than 30 km/h:", ProtectionAction.Release);

    private ProtectionNotice BrakingNotice
    {
        get
        {
            var why = "Forced braking: " + (_again ? "the train did not stop after the last one." : Braking switch
            {
                PzbBraking.NotAcknowledged => $"a signal announced a stop or a low speed, and nobody acknowledged it within {TimeToAcknowledge:0} seconds.",
                PzbBraking.TooFast => $"only {_brakedAt:0} km/h were allowed here because of the last signal.",
                PzbBraking.ReleasedTooEarly => "the PZB was released although the next signal is not clear.",
                PzbBraking.PassedStop => "the train passed a signal at stop.",
                _ => $"this train may run at most {_top - 5:0} km/h.",
            });
            return Braking == PzbBraking.TopSpeed ? new(why, "The brake lets go by itself.", null, true)
                : _speed > ReleasableNow ? new(why, _again ? "Wait until the train stands." : $"Wait until the train is slower than {Releasable:0} km/h.", null, true)
                : new(why, "", ProtectionAction.Release, true);
        }
    }
}
