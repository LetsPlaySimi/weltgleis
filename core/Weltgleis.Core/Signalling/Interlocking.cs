using Weltgleis.Core.Network;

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
    private double[] _diverging = [];     // route distances of switches taken off their straight side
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
            PassedAtStop += _route.Count(s => s.IsMain && s.State == Indication.Stop
                && s.RouteDistance > _front && s.RouteDistance <= front);
        _front = front;

        var mains = _route.Where(s => s.IsMain).ToArray();
        for (var i = 0; i < mains.Length; i++)
        {
            var (signal, at) = (mains[i], mains[i].RouteDistance!.Value);
            var end = i + 1 < mains.Length ? mains[i + 1].RouteDistance!.Value : _line.End;
            var stop = front > at || at >= stopAt - Tolerance || _held.Contains(signal.Data.Id)
                || (occupied?.Any(o => o.To > at && o.From < end) ?? false);
            var diverging = _diverging.Any(d => d > at && d <= end);
            Set(signal, stop ? Indication.Stop : diverging ? Indication.Slow : Indication.Proceed);
        }
        foreach (var signal in Signals.Where(s => s.IsMain && s.RouteDistance is null)) Set(signal, Indication.Stop);
        foreach (var signal in Signals) Show(signal, mains);
    }

    private void Set(Signal signal, Indication state)
    {
        var states = signal.Data.Tags.GetValueOrDefault(signal.Combined is null ? "main:states" : "combined:states");
        AspectRule? Lit(Indication? own) => signal.Main is { } main ? Choose(main, states, own, null) : null;

        // What the signal is built for decides: an exit that only knows "slow" never shows "proceed".
        if (state != Indication.Stop && Lit(state) is null && Lit(Other(state)) is not null) state = Other(state)!.Value;
        signal.State = state;
        // The aspect or the signal names the speed, otherwise the rules do.
        signal.SlowSpeedKmh = state != Indication.Slow ? 0
            : Lit(state)?.SpeedKmh ?? (signal.Speeds.Count > 0 ? signal.Speeds.Min() : _rules.SlowSpeedKmh);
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
            signal.MainAspect = Choose(combined, states.GetValueOrDefault("combined:states"), signal.State, announced);
            signal.DistantAspect = signal.State == Indication.Stop ? null : signal.MainAspect;
        }
        else
        {
            signal.MainAspect = signal.Main is { } main
                ? Choose(main, states.GetValueOrDefault("main:states"), signal.State, null)
                : signal.Shunting is { } shunting ? Choose(shunting, null, Indication.Stop, null) : null;
            // On the same mast as a main signal at stop, the distant signal is dark.
            signal.DistantAspect = signal.Distant is { } distant && signal.State != Indication.Stop
                ? Choose(distant, states.GetValueOrDefault("distant:states"), null, announced)
                : null;
        }

        var light = states.GetValueOrDefault("speed_limit:form") == "light";
        signal.ShownSpeed = signal.Speeds.Count == 0 ? null
            : !light ? signal.Speeds[0]
            : signal.State == Indication.Slow ? signal.SlowSpeedKmh : null;
        var lightAhead = states.GetValueOrDefault("speed_limit_distant:form") == "light";
        var slowAhead = signal.State != Indication.Stop && announced == Indication.Slow;
        signal.ShownDistantSpeed = !lightAhead ? signal.SpeedsDistant.Count > 0 ? signal.SpeedsDistant[0] : null
            : slowAhead ? next!.SlowSpeedKmh : null;
    }

    /// <summary>
    /// The first aspect that fits and that the signal can show according to the map. A distant signal that cannot
    /// announce one of "slow" and "proceed" announces the other.
    /// </summary>
    private static AspectRule? Choose(SignalType type, string? states, Indication? own, Indication? next)
    {
        AspectRule? First(Indication? wanted, Indication? ahead) => type.Aspects?.FirstOrDefault(a =>
            (a.Own is null || a.Own == wanted) && (a.Next is null || a.Next == ahead) && Possible(states, a.Name));

        return First(own, next) ?? First(own, Other(next));
    }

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
        for (var a = 0; a < graph.Count; a++)
        {
            if ((graph[a] - at).Length > 4 * TrackGraph.Spacing) continue;
            foreach (var b in graph.Neighbours(a))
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

        // Right of the track unless the map says left; between two close tracks, halfway.
        var side = data.Tags.GetValueOrDefault("position") == "left" ? -1 : 1;
        var offset = Beside;
        foreach (var other in tracks.CrossSection(found.Point, found.Forward, Neighbourhood))
            if (other.Offset * side > 1) offset = Math.Min(offset, other.Offset * side / 2);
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
        var diverging = new List<double>();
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
            if (i > 0 && (Diverges(points[i - 1], points[i], points[i + 1]) || Diverges(points[i + 1], points[i], points[i - 1])))
                diverging.Add(distance);
            distance += length;
        }

        foreach (var signal in Signals)
            signal.RouteDistance = found.TryGetValue(signal, out var place) ? place.At : null;
        _route = Signals.Where(s => s.RouteDistance is not null).OrderBy(s => s.RouteDistance).ToArray();
        _diverging = diverging.ToArray();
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
