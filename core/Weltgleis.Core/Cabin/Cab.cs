using Weltgleis.Core.Variables;

namespace Weltgleis.Core.Cabin;

/// <summary>
/// The working of a cab without its picture: connects levers, buttons, gauges, lamps and screens to the variables of the
/// simulation. What this version of the game does not know is left out and named in <see cref="Problems"/>.
/// </summary>
public sealed class Cab
{
    /// <summary>A lever, switch or button.</summary>
    public sealed class Control
    {
        private readonly Variable? _variable;
        private readonly Action _press, _release;
        // Where a lever was when it was taken hold of, and whether it was pulled at since.
        private double _start;
        private bool _pulled;

        internal Control(CabControl definition, Variable? variable, Action press, Action release) =>
            (Definition, _variable, _press, _release) = (definition, variable, press, release);

        public CabControl Definition { get; }
        public bool IsPressed { get; private set; }
        public double Minimum => Math.Max(_variable?.Minimum ?? 0, Ends.Low);
        public double Maximum => Math.Min(_variable?.Maximum ?? 1, Ends.High);
        /// <summary>What its movement shows. Always read from the variable, so that the keyboard and the API move it as well.</summary>
        public double Value => _variable?.Value ?? (IsPressed ? 1 : 0);

        // A lever cannot be moved further than its picture.
        private (double Low, double High) Ends => (Definition.Turn ?? Definition.Slide)?.Points is { } points
            ? (points[0][0], points[^1][0]) : (double.MinValue, double.MaxValue);

        public void Press()
        {
            if (IsPressed) return;
            IsPressed = true;
            (_start, _pulled) = (Value, false);
            _press();
            if (Definition.Kind == ControlKind.Switch) Next();
        }

        // On to the next position, and from the last one to the first.
        private void Next()
        {
            if (_variable is null) return;
            var positions = Definition.Positions ?? [0, 1];
            var now = Array.IndexOf(positions, positions.MinBy(p => Math.Abs(p - _variable.Value)));
            _variable.TryWrite(positions[(now + 1) % positions.Length]);
        }

        public void Release()
        {
            if (!IsPressed) return;
            IsPressed = false;
            _release();
            if (Definition.Kind != ControlKind.Lever || _variable is null || Definition.Positions is not { } positions) return;
            // A lever that only knows positions, such as the one for the direction, also goes on with a click.
            if (!_pulled && !Definition.Springs && positions.Length > 1 && _variable.Kind != VariableKind.Number)
            {
                Next();
                return;
            }
            var nearest = Definition.Springs ? positions[0] : positions.MinBy(p => Math.Abs(p - _variable.Value));
            if (Definition.Springs || Math.Abs(nearest - _variable.Value) < (Maximum - Minimum) * Catch) _variable.TryWrite(nearest);
        }

        /// <summary>Puts a lever somewhere, as far as it goes.</summary>
        public void MoveTo(double value)
        {
            if (Definition.Kind != ControlKind.Lever) return;
            // A hand is never quite still.
            _pulled |= Math.Abs(value - _start) > (Maximum - Minimum) * Click;
            _variable?.TryWrite(Math.Clamp(value, Minimum, Maximum));
        }
    }

    public sealed record Gauge(CabGauge Definition, Func<double> Value);

    public sealed record Lamp(CabLamp Definition, Func<double> On);

    /// <summary>Something on a screen with its formulas ready to use. Which of them there are depends on the kind.</summary>
    public sealed record Element(ScreenElement Definition, Func<bool> IsShown)
    {
        public Func<double> Value { get; init; } = () => 0;
        public Func<double> Max { get; init; } = () => 1;
        public Func<string> Text { get; init; } = () => "";
        public IReadOnlyList<(DialMark Definition, Func<double> Value, Func<bool> IsShown)> Marks { get; init; } = [];
        public Action Press { get; init; } = () => { };
        public Action Release { get; init; } = () => { };
    }

    public sealed class Screen
    {
        private readonly IReadOnlyList<Element>[] _pages;
        private readonly Func<bool> _on;
        private Element? _pressed;

        internal Screen(CabScreen definition, IReadOnlyList<Element>[] pages, Func<bool> on) => (Definition, _pages, _on) = (definition, pages, on);

        public CabScreen Definition { get; }
        public int Page { get; internal set; }
        public string PageName => Definition.Pages.GetAt(Page).Key;
        public bool IsOn => _on();
        /// <summary>What can be seen now, from the back to the front.</summary>
        public IEnumerable<Element> Shown => IsOn ? _pages[Page].Where(e => e.IsShown()) : [];
        /// <summary>The button on the screen that is being pressed.</summary>
        public Element? Pressed => _pressed;

        /// <summary>The button at a place, in pixels.</summary>
        public Element? ButtonAt(double x, double y) => Shown.LastOrDefault(e => e.Definition is ButtonElement b
            && x >= b.At[0] && y >= b.At[1] && x <= b.At[0] + b.Size[0] && y <= b.At[1] + b.Size[1]);

        public void Press(double x, double y)
        {
            Release();
            _pressed = ButtonAt(x, y);
            _pressed?.Press();
        }

        public void Release()
        {
            var pressed = _pressed;
            _pressed = null;
            pressed?.Release();
        }
    }

    private const double Catch = 0.04; // share of its way within which a lever clicks into a position
    private const double Click = 0.08; // share of its way up to which a lever was clicked and not pulled

    private readonly VariableRegistry _registry;
    private readonly List<string> _problems = [];
    private readonly Dictionary<string, Screen> _screens = [];

    /// <summary>Also registers the variables of the cab itself. The definition has to be without <see cref="CabDefinition.Problems"/>.</summary>
    public Cab(CabDefinition definition, VariableRegistry registry)
    {
        (Definition, _registry) = (definition, registry);
        foreach (var own in definition.Variables)
        {
            var value = own.Start;
            registry.Add(new Variable(OwnVariable.Prefix + own.Name, own is { Whole: true, Min: 0, Max: 1 } ? VariableKind.Switch : own.Whole ? VariableKind.Integer : VariableKind.Number,
                own.Unit, () => value, v => value = v, own.Min, own.Max));
        }
        // The pages first, because buttons and formulas anywhere may use them.
        foreach (var screen in definition.Screens)
            registry.Add(new Variable(screen.PageVariable, VariableKind.Integer, "", () => _screens.GetValueOrDefault(screen.Id)?.Page ?? 0,
                v => { if (_screens.TryGetValue(screen.Id, out var shown)) shown.Page = (int)v; }, 0, screen.Pages.Count - 1));
        foreach (var screen in definition.Screens)
            _screens[screen.Id] = new(screen, screen.Pages.Values.Select(page => (IReadOnlyList<Element>)screen.Always.Concat(page.Elements)
                .Select(e => Try($"screen {screen.Id}", () => Bind(e, screen))).OfType<Element>().ToList()).ToArray(), Try($"screen {screen.Id}", () => Condition(screen.On)) ?? (() => true));
        Controls = definition.Controls.Select(c => Try(c.Part, () => new Control(c, c.Variable is null ? null : Writable(c.Variable), Actions(c.Press, null), Actions(c.Release, null))))
            .Concat(definition.Screens.SelectMany(s => s.Pages.Values.SelectMany(p => p.Keys.Keys).Distinct().Select(k => Key(s, k)))).OfType<Control>().ToList();
        Gauges = definition.Gauges.Select(g => Try(g.Part, () => new Gauge(g, Expression.Parse(g.Value).Bind(registry)))).OfType<Gauge>().ToList();
        Lamps = definition.Lamps.Select(l => Try(l.Part, () => new Lamp(l, Expression.Parse(l.On).Bind(registry)))).OfType<Lamp>().ToList();
    }

    public CabDefinition Definition { get; }
    public IReadOnlyList<Control> Controls { get; }
    public IReadOnlyList<Gauge> Gauges { get; }
    public IReadOnlyList<Lamp> Lamps { get; }
    public IEnumerable<Screen> Screens => _screens.Values;
    /// <summary>What was left out, and why.</summary>
    public IReadOnlyList<string> Problems => _problems;

    /// <summary>A button beside a screen, which does something else on every page.</summary>
    private Control? Key(CabScreen screen, string part)
    {
        var pages = screen.Pages.Values.Select(p => Try(part, () => Actions(p.Keys.GetValueOrDefault(part) ?? [], screen)) ?? (() => { })).ToArray();
        return new(new() { Part = part, Kind = ControlKind.Button, Slide = new(Axis.Y, [[0, 0], [1, 0.002]]) }, null, () =>
        {
            if (_screens[screen.Id] is { IsOn: true } shown) pages[shown.Page]();
        }, () => { });
    }

    private T? Try<T>(string what, Func<T> make) where T : class
    {
        try
        {
            return make();
        }
        catch (CabException e)
        {
            _problems.Add($"{what}: {e.Message}");
            return null;
        }
    }

    private Variable Writable(string name) => _registry.TryGet(name, out var variable) && variable!.IsWritable ? variable
        : throw new CabException($"There is nothing called {name} that can be set.");

    private Func<bool> Condition(string? text)
    {
        if (text is null) return () => true;
        var value = Expression.Parse(text).Bind(_registry);
        return () => value() != 0;
    }

    private Action Actions(CabAction[] actions, CabScreen? own)
    {
        var all = actions.Select(action =>
        {
            if (action.Set is null)
            {
                var screen = action.Screen ?? own!.Id;
                var page = Definition.Screens.First(s => s.Id == screen).Pages.IndexOf(action.Page!);
                return () => _screens[screen].Page = page;
            }
            var (variable, value) = (Writable(action.Set), Expression.Parse(action.To ?? "1").Bind(_registry));
            return (Action)(() => variable.TryWrite(value()));
        }).ToArray();
        return () => { foreach (var act in all) act(); };
    }

    private Element Bind(ScreenElement element, CabScreen screen)
    {
        var bound = new Element(element, Condition(element.When));
        Func<double> Value(string formula) => Expression.Parse(formula).Bind(_registry);
        return element switch
        {
            TextElement text => bound with { Text = TextTemplate.Parse(text.Text).Bind(_registry) },
            BarElement bar => bound with { Value = Value(bar.Value), Max = Value(bar.Max) },
            DialElement dial => bound with { Value = Value(dial.Value), Marks = dial.Marks.Select(m => (m, Value(m.Value), Condition(m.When))).ToList() },
            ButtonElement button => bound with { Text = TextTemplate.Parse(button.Text).Bind(_registry), Press = Actions(button.Press, screen), Release = Actions(button.Release, screen) },
            _ => bound,
        };
    }
}
