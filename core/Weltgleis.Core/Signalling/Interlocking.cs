using Weltgleis.Core.Network;
using Weltgleis.Core.Units;

namespace Weltgleis.Core.Signalling;

/// <summary>
/// Sets every signal according to the route and the trains. A main signal protects the block up to the next one.
/// It only clears for the route that is set: signals beside the route, behind the train or beyond the
/// destination stay at stop.
/// </summary>
public sealed class Interlocking
{
    private const double OnTrack = 3;     // m, a signal belongs to the track this close to it
    private const double Tolerance = 1;   // m
    private const double Beside = 2.7, Neighbourhood = 5.5; // m, mast from the track centre; next track looked for
    private const double LookAlong = 40;                    // m, how far a switch leg is followed to judge it
    private const double DivergingFrom = Math.PI / 180;     // rad, estimate: below this two legs count as alike

    private readonly RouteLine _line;
    private readonly SignalRules _rules;
    private readonly HashSet<long> _held = [];
    private Signal[] _route = [];         // signals of the route, in driving order
    // Switches taken off their straight side: where on the route, and the speed limit there in km/h, 0 if unknown.
    private (double At, double LimitKmh)[] _diverging = [];
    private double _front = double.NegativeInfinity;

    public Interlocking(RouteLine line, SignalRules rules)
    {
        (_line, _rules) = (line, rules);
        var tracks = new TrackIndex(line.Graph);
        Signals = (line.Graph.Data.Signals ?? []).Select(s => Place(s, tracks)).OfType<Signal>().ToList();
        Lay();
        line.Changed += Lay;
    }

    public IReadOnlyList<Signal> Signals { get; }
    /// <summary>How often a train has passed a signal at stop.</summary>
    public int PassedAtStop { get; private set; }

    public bool IsHeld(long id) => _held.Contains(id);

    /// <summary>Keeps a signal at stop, as a signaller would.</summary>
    public void Hold(long id, bool hold)
    {
        if (hold) _held.Add(id);
        else _held.Remove(id);
    }

    /// <summary>The next main signal in front of a place on the route.</summary>
    public Signal? NextMain(double from) => _route.FirstOrDefault(s => s.IsMain && s.RouteDistance > from);

    /// <param name="front">Route distance of the front of the train.</param>
    /// <param name="stopAt">Route distance where the front comes to rest at the destination.</param>
    /// <param name="occupied">Stretches of the route that other trains are on.</param>
    public void Update(double front, double stopAt, IReadOnlyList<(double From, double To)>? occupied = null)
    {
        // Passing a signal is judged by what it showed before the train reached it.
        if (front > _front)
            PassedAtStop += _route.Count(s => s.State == Indication.Stop
                && s.RouteDistance > _front && s.RouteDistance <= front);
        _front = front;

        var mains = _route.Where(s => s.IsMain).ToArray();
        for (var i = 0; i < mains.Length; i++)
        {
            var (signal, at) = (mains[i], mains[i].RouteDistance!.Value);
            var end = i + 1 < mains.Length ? mains[i + 1].RouteDistance!.Value : _line.End;
            var stop = front > at || at >= stopAt - Tolerance || _held.Contains(signal.Data.Id)
                || (occupied?.Any(o => o.To > at && o.From < end) ?? false);
            var diverging = _diverging.Where(d => d.At > at && d.At <= end).ToArray();
            var limit = diverging.Where(d => d.LimitKmh > 0).Select(d => d.LimitKmh).DefaultIfEmpty(0).Min();
            Set(signal, stop ? Indication.Stop : diverging.Length > 0 ? Indication.Slow : Indication.Proceed, limit);
        }
        foreach (var signal in _route.Where(s => !s.IsMain && s.Shunting?.Aspects is not null))
        {
            // It clears together with the main signal whose route it lies in.
            var at = signal.RouteDistance!.Value;
            var guard = mains.LastOrDefault(m => m.RouteDistance <= at);
            var waiting = guard is { State: Indication.Stop } && front <= guard.RouteDistance;
            signal.State = front > at || at >= stopAt - Tolerance || waiting ? Indication.Stop : Indication.Proceed;
        }
        foreach (var signal in Signals.Where(s => s.RouteDistance is null))
            if (signal.IsMain) Set(signal, Indication.Stop, 0);
            else if (signal.Shunting?.Aspects is not null) signal.State = Indication.Stop;
        foreach (var signal in Signals) Show(signal, mains);
    }

    /// <param name="limit">Speed limit over the diverging switches of the block in km/h, 0 if unknown.</param>
    private void Set(Signal signal, Indication state, double limit)
    {
        if (state != Indication.Stop && signal.Main is { } main)
        {
            // What the signal is built for decides.
            var (slow, proceed) = (Pick(main, signal.States, Indication.Slow, null), Pick(main, signal.States, Indication.Proceed, null));
            var nothingForSlow = !signal.HasOwnSpeed && slow?.Own != Indication.Slow;
            if (state == Indication.Slow && nothingForSlow && proceed is not null) state = Indication.Proceed;
            else if (state == Indication.Proceed && slow is not null
                     && (proceed is null || signal.HasFixedSpeed && ReferenceEquals(slow, proceed))) state = Indication.Slow;
        }
        signal.State = state;
        signal.SlowSpeedKmh = state == Indication.Slow ? SlowSpeed(signal, limit) : 0;
    }

    /// <summary>The highest figure of the signal that the switches allow; without figures, what the rules say.</summary>
    private double SlowSpeed(Signal signal, double limit)
    {
        if (!signal.HasOwnSpeed) return _rules.SlowSpeedKmh;
        if (signal.Speeds.Count > 0)
            return signal.Speeds.Where(v => v <= limit + 0.5).DefaultIfEmpty(signal.Speeds.Min()).Max();
        // A display whose figures the map does not list.
        return limit > 0 ? Math.Floor(limit / _rules.DigitUnitKmh + 0.01) * _rules.DigitUnitKmh : _rules.SlowSpeedKmh;
    }

    private static Indication? Other(Indication? indication) => indication switch
    {
        Indication.Slow => Indication.Proceed,
        Indication.Proceed => Indication.Slow,
        _ => indication,
    };

    /// <summary>Picks the lamps and figures for the state of a signal and of the one after it.</summary>
    private void Show(Signal signal, Signal[] mains)
    {
        Signal? next = null;
        if (signal.RouteDistance is { } at) next = mains.FirstOrDefault(m => m.RouteDistance > at + Tolerance);
        var announced = next?.State ?? Indication.Stop;
        var states = signal.Data.Tags;

        if (signal.Combined is { } combined)
        {
            signal.MainAspect = Choose(combined, signal.States, signal.State, announced);
            signal.DistantAspect = signal.State == Indication.Stop ? null : signal.MainAspect;
        }
        else
        {
            signal.MainAspect = (signal.Main ?? signal.Shunting) is { } head
                ? Choose(head, signal.States, signal.State, null)
                : null;
            // On the same mast as a main signal at stop, the distant signal is dark.
            signal.DistantAspect = signal.Distant is { } distant && !(signal.IsMain && signal.State == Indication.Stop)
                ? Choose(distant, states.GetValueOrDefault("distant:states"), null, announced)
                : null;
        }

        signal.ShownSpeed = signal.HasOwnSpeed && signal.HasSpeedLight
            ? signal.State == Indication.Slow ? signal.SlowSpeedKmh : null
            : signal.Speeds.Count > 0 ? signal.Speeds[0] : null;
        var lightAhead = states.GetValueOrDefault("speed_limit_distant:form") == "light";
        var slowAhead = signal.State != Indication.Stop && announced == Indication.Slow;
        signal.ShownDistantSpeed = !lightAhead ? signal.SpeedsDistant.Count > 0 ? signal.SpeedsDistant[0] : null
            : slowAhead ? next!.SlowSpeedKmh : null;
    }

    /// <summary>The first aspect that fits and that the signal can show according to the map.</summary>
    private static AspectRule? Pick(SignalType type, string? states, Indication? own, Indication? next) =>
        type.Aspects?.FirstOrDefault(a =>
            (a.Own is null || a.Own == own) && (a.Next is null || a.Next == next) && Possible(states, a.Name));

    /// <summary>Like <see cref="Pick"/>, but a signal that lacks one of "slow" and "proceed" shows the other.</summary>
    private static AspectRule? Choose(SignalType type, string? states, Indication? own, Indication? next) =>
        Pick(type, states, own, next) ?? Pick(type, states, own, Other(next))
        ?? Pick(type, states, Other(own), next) ?? Pick(type, states, Other(own), Other(next));

    /// <summary>The map lists states such as "DE-ESO:hp0;DE-ESO:hp2"; "?" means there may be more.</summary>
    private static bool Possible(string? states, string aspect)
    {
        if (states is null || states.Contains('?')) return true;
        var code = aspect.Split(' ')[0];
        // Stop is always possible, whatever it is called.
        return code.EndsWith('0')
            || states.Split(';').Any(s => s.Split(':')[^1].Equals(code, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Puts a signal on the smoothed track. Returns null if no track is near.</summary>
    private Signal? Place(SignalData data, TrackIndex tracks)
    {
        var graph = _line.Graph;
        var at = new Point(data.X, data.Z);
        (double Distance, Point Point, double Height, Point Forward)? best = null;
        foreach (var (p, q) in tracks.Near(at, OnTrack + TrackGraph.Spacing))
        {
            foreach (var (a, b) in new[] { (p, q), (q, p) })
            {
                var direction = graph[b] - graph[a];
                var along = direction.X * data.Dx + direction.Z * data.Dz;
                if (along <= 0.5 * direction.Length) continue; // only the direction the signal is meant for
                var (distance, t) = Project(at, graph[a], graph[b]);
                if (distance > OnTrack || best?.Distance <= distance) continue;
                best = (distance, graph[a] + direction * t,
                    graph.Height(a) + (graph.Height(b) - graph.Height(a)) * t, direction * (1 / direction.Length));
            }
        }
        if (best is not { } found) return null;

        // Right of the track unless the map says otherwise; between two close tracks, halfway. Where the map does not name
        // a side and there is no room on the right, on the left.
        if (data.Tags.GetValueOrDefault("position") == "in_track")
            return new Signal(data, _rules, found.Point, found.Height, found.Forward, 0);
        var others = tracks.CrossSection(found.Point, found.Forward, Neighbourhood);
        double Room(int to) => others.Where(o => o.Offset * to > 1).Select(o => o.Offset * to / 2).Append(Beside).Min();
        var side = data.Tags.GetValueOrDefault("position") == "left" ? -1 : 1;
        if (!data.Tags.ContainsKey("position") && Room(1) < SignalGantries.Room && Room(-1) >= SignalGantries.Room) side = -1;
        var offset = Room(side);
        return new Signal(data, _rules, found.Point, found.Height, found.Forward, side * offset);
    }

    private static (double Distance, double Fraction) Project(Point at, Point a, Point b)
    {
        var (from, direction) = (at - a, b - a);
        var t = Math.Clamp((from.X * direction.X + from.Z * direction.Z)
            / Math.Max(direction.X * direction.X + direction.Z * direction.Z, 1e-9), 0, 1);
        return ((from - direction * t).Length, t);
    }

    /// <summary>Finds which signals apply to the route and where the route takes switches off the straight.</summary>
    private void Lay()
    {
        var graph = _line.Graph;
        var points = _line.Points;
        var found = new Dictionary<Signal, (double Off, double At)>();
        var diverging = new List<(double, double)>();
        var near = Signals.ToLookup(s => CellOf(s.At));
        var distance = 0.0;
        for (var i = 0; i + 1 < points.Count; i++)
        {
            var (a, b) = (graph[points[i]], graph[points[i + 1]]);
            var length = (b - a).Length;
            var (x, z) = CellOf(a);
            for (var dx = -1; dx <= 1; dx++)
                for (var dz = -1; dz <= 1; dz++)
                    foreach (var signal in near[(x + dx, z + dz)])
                    {
                        if ((b - a).X * signal.Forward.X + (b - a).Z * signal.Forward.Z <= 0.5 * length) continue;
                        var (off, t) = Project(signal.At, a, b);
                        if (off <= 1 && (!found.TryGetValue(signal, out var known) || off < known.Off))
                            found[signal] = (off, distance + t * length);
                    }

            // Facing a switch its legs lie ahead, trailing it they lie behind.
            if (i > 0 && Diverges(points[i - 1], points[i], points[i + 1])) diverging.Add((distance, Limit(points[i], points[i + 1])));
            if (i > 0 && Diverges(points[i + 1], points[i], points[i - 1])) diverging.Add((distance, Limit(points[i - 1], points[i])));
            distance += length;
        }

        foreach (var signal in Signals)
            signal.RouteDistance = found.TryGetValue(signal, out var place) ? place.At : null;
        _route = Signals.Where(s => s.RouteDistance is not null).OrderBy(s => s.RouteDistance).ToArray();
        _diverging = diverging.ToArray();

        double Limit(int from, int to) => SpeedConversion.ToKilometresPerHour(
            graph.IsForward(from, to) ? graph.Way(from, to).SpeedForward : graph.Way(from, to).SpeedBackward);
    }

    /// <summary>
    /// Whether running between the stem of a switch and one of its legs is the diverging way: this leg bends away
    /// from how the track ran before, while another one carries on like it.
    /// </summary>
    private bool Diverges(int stem, int at, int leg)
    {
        var graph = _line.Graph;
        var legs = graph.Continuations(stem, at).ToList();
        if (legs.Count < 2 || !legs.Contains(leg)) return false;
        // One 5 m segment is too short to tell: a fast switch turns only a quarter of a degree there.
        var (near, far) = (Ahead(at, stem, LookAlong), Ahead(at, stem, 2 * LookAlong));
        var approach = graph[at] - near;
        var curve = Turn(near - far, approach);
        double Off(int next) => Math.Abs(Turn(approach, Ahead(at, next, LookAlong) - graph[at]) - curve);
        return Off(leg) > legs.Min(next => Off(next)) + DivergingFrom;
    }

    /// <summary>The place about so many metres on when running from one point over the next, keeping straight on.</summary>
    private Point Ahead(int from, int at, double metres)
    {
        var graph = _line.Graph;
        for (var gone = (graph[at] - graph[from]).Length; gone < metres;)
        {
            var next = graph.Continuations(from, at).DefaultIfEmpty(-1).First();
            if (next < 0) break;
            gone += (graph[next] - graph[at]).Length;
            (from, at) = (at, next);
        }
        return graph[at];
    }

    private static double Turn(Point a, Point b) => Math.Atan2(a.X * b.Z - a.Z * b.X, a.X * b.X + a.Z * b.Z);

    private static (int, int) CellOf(Point p) => ((int)Math.Floor(p.X / 50), (int)Math.Floor(p.Z / 50));
}
