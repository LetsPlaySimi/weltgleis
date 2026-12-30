using System.Globalization;
using Weltgleis.Core.Variables;

namespace Weltgleis.Core.Cabin;

/// <summary>Something in the description of a cab that cannot work.</summary>
public sealed class CabException(string message) : Exception(message);

/// <summary>
/// A small formula over variables, such as "train.traction_force / 1000" or "cab.afb.speed_kmh > 0 and not cab.sander".
/// It can only calculate, so that descriptions from strangers can do no harm. True is 1, false is 0, everything else than 0
/// counts as true. Dividing by zero gives 0.
/// </summary>
public sealed class Expression
{
    private const int Longest = 500, Deepest = 40;

    private delegate Func<double> Binder(Func<string, Func<double>> find);

    private readonly Binder _bind;

    private Expression(string text, Binder bind, IReadOnlyList<string> names) => (Text, _bind, Names) = (text, bind, names);

    public string Text { get; }
    /// <summary>The variables in it.</summary>
    public IReadOnlyList<string> Names { get; }

    /// <summary>Throws a <see cref="CabException"/> if it is not a formula.</summary>
    public static Expression Parse(string text)
    {
        if (text.Length > Longest) throw new CabException($"The formula \"{text[..40]}...\" is too long.");
        var parser = new Parser(text);
        return new(text, parser.All(), parser.Names.Distinct().ToList());
    }

    /// <summary>Connects it to the variables. Throws a <see cref="CabException"/> if one does not exist.</summary>
    public Func<double> Bind(VariableRegistry registry)
    {
        var read = _bind(name => registry.TryGet(name, out var variable) && variable!.Kind != VariableKind.Text
            ? () => variable.Value : throw new CabException($"There is no value called {name}."));
        return () => read() is var value && double.IsFinite(value) ? value : 0;
    }

    /// <summary>One method for each level of precedence, the weakest first.</summary>
    private sealed class Parser(string text)
    {
        private static readonly string[] Words = ["and", "or", "not"];
        private int _at, _depth;

        public List<string> Names { get; } = [];

        public Binder All()
        {
            var whole = Choice();
            Skip();
            return _at == text.Length ? whole : throw Wrong();
        }

        private CabException Wrong() => new($"\"{text}\" is not a formula: something is wrong at \"{(_at < text.Length ? text[_at..] : "the end")}\".");

        private void Skip()
        {
            while (_at < text.Length && text[_at] == ' ') _at++;
        }

        private bool Take(string symbol)
        {
            Skip();
            if (string.CompareOrdinal(text, _at, symbol, 0, symbol.Length) != 0) return false;
            if (char.IsLetter(symbol[0]) && _at + symbol.Length < text.Length && IsName(text[_at + symbol.Length])) return false;
            _at += symbol.Length;
            return true;
        }

        private void Need(string symbol)
        {
            if (!Take(symbol)) throw Wrong();
        }

        private static bool IsName(char c) => char.IsAsciiLetterOrDigit(c) || c is '_' or '.';

        private static Binder Join(Binder a, Binder b, Func<double, double, double> join) => find =>
        {
            var (left, right) = (a(find), b(find));
            return () => join(left(), right());
        };

        private Binder Choice()
        {
            if (++_depth > Deepest) throw new CabException($"The formula \"{text}\" is nested too deeply.");
            var condition = Any();
            if (Take("?"))
            {
                var yes = Choice();
                Need(":");
                var (test, no) = (condition, Choice());
                condition = find =>
                {
                    var (i, a, b) = (test(find), yes(find), no(find));
                    return () => i() != 0 ? a() : b();
                };
            }
            _depth--;
            return condition;
        }

        private Binder Any()
        {
            var left = Both();
            while (Take("or")) left = Join(left, Both(), (a, b) => a != 0 || b != 0 ? 1 : 0);
            return left;
        }

        private Binder Both()
        {
            var left = Compared();
            while (Take("and")) left = Join(left, Compared(), (a, b) => a != 0 && b != 0 ? 1 : 0);
            return left;
        }

        private Binder Compared()
        {
            var left = Sum();
            if (Take("<=")) return Join(left, Sum(), (a, b) => a <= b ? 1 : 0);
            if (Take(">=")) return Join(left, Sum(), (a, b) => a >= b ? 1 : 0);
            if (Take("==")) return Join(left, Sum(), (a, b) => a == b ? 1 : 0);
            if (Take("!=")) return Join(left, Sum(), (a, b) => a != b ? 1 : 0);
            if (Take("<")) return Join(left, Sum(), (a, b) => a < b ? 1 : 0);
            return Take(">") ? Join(left, Sum(), (a, b) => a > b ? 1 : 0) : left;
        }

        private Binder Sum()
        {
            var left = Product();
            while (true)
            {
                if (Take("+")) left = Join(left, Product(), (a, b) => a + b);
                else if (Take("-")) left = Join(left, Product(), (a, b) => a - b);
                else return left;
            }
        }

        private Binder Product()
        {
            var left = Single();
            while (true)
            {
                if (Take("*")) left = Join(left, Single(), (a, b) => a * b);
                else if (Take("/")) left = Join(left, Single(), (a, b) => b == 0 ? 0 : a / b);
                else if (Take("%")) left = Join(left, Single(), (a, b) => b == 0 ? 0 : a % b);
                else return left;
            }
        }

        private Binder Single()
        {
            if (++_depth > Deepest) throw new CabException($"The formula \"{text}\" is nested too deeply.");
            var value = Term();
            _depth--;
            return value;
        }

        private Binder Term()
        {
            if (Take("not")) return Change(Single(), v => v == 0 ? 1 : 0);
            if (Take("-")) return Change(Single(), v => -v);
            if (Take("("))
            {
                var inside = Choice();
                Need(")");
                return inside;
            }
            Skip();
            var start = _at;
            if (_at < text.Length && char.IsAsciiDigit(text[_at]))
            {
                while (_at < text.Length && (char.IsAsciiDigit(text[_at]) || text[_at] == '.')) _at++;
                if (!double.TryParse(text.AsSpan(start, _at - start), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number)) throw Wrong();
                return _ => () => number;
            }
            while (_at < text.Length && IsName(text[_at])) _at++;
            var name = text[start.._at];
            if (name.Length == 0 || !char.IsAsciiLetter(name[0]) || Words.Contains(name)) throw Wrong();
            if (Take("(")) return Function(name);
            Names.Add(name);
            return find => find(name);
        }

        private static Binder Change(Binder value, Func<double, double> change) => find =>
        {
            var read = value(find);
            return () => change(read());
        };

        private Binder Function(string name)
        {
            var inside = new List<Binder> { Choice() };
            while (Take(",")) inside.Add(Choice());
            Need(")");
            return (name, inside.Count) switch
            {
                ("abs", 1) => Change(inside[0], Math.Abs),
                ("round", 1) => Change(inside[0], v => Math.Round(v, MidpointRounding.AwayFromZero)),
                ("floor", 1) => Change(inside[0], Math.Floor),
                ("min", 2) => Join(inside[0], inside[1], Math.Min),
                ("max", 2) => Join(inside[0], inside[1], Math.Max),
                _ => throw new CabException($"\"{text}\": there is no function {name} with {inside.Count} values, only abs, round, floor, min and max."),
            };
        }
    }
}

/// <summary>A text with values in it, such as "AFB {cab.afb.speed_kmh:0} km/h". See docs/cab-format.md for the formats.</summary>
public sealed class TextTemplate
{
    private readonly List<(string Plain, Expression? Value, string? Name, string Format)> _parts = [];

    /// <summary>The formulas in it, which includes the names of texts.</summary>
    public IEnumerable<string> Names => _parts.SelectMany(p => p.Value?.Names ?? []);

    public static TextTemplate Parse(string text)
    {
        var template = new TextTemplate();
        for (var at = 0; at < text.Length;)
        {
            var open = text.IndexOf('{', at);
            if (open < 0) open = text.Length;
            if (open > at) template._parts.Add((text[at..open], null, null, ""));
            if (open == text.Length) break;
            var close = text.IndexOf('}', open);
            if (close < 0) throw new CabException($"\"{text}\": a closing bracket is missing.");
            var inside = text[(open + 1)..close];
            // The format is behind the last colon, unless that belongs to a choice.
            var colon = inside.LastIndexOf(':');
            var format = colon >= 0 && IsFormat(inside[(colon + 1)..]) ? inside[(colon + 1)..].Trim() : "0";
            var value = Expression.Parse(colon >= 0 && IsFormat(inside[(colon + 1)..]) ? inside[..colon] : inside);
            template._parts.Add(("", value, value.Names is [var name] && name == value.Text.Trim() ? name : null, format));
            at = close + 1;
        }
        return template;
    }

    private static bool IsFormat(string text) => text.Trim() is "time" or "clock" || text.Trim() is { Length: > 0 and < 12 } format && format.All(c => c is '0' or '#' or '.' or '+') && !format.All(c => c == '.');

    /// <summary>Connects it to the variables. A name alone may be that of a text.</summary>
    public Func<string> Bind(VariableRegistry registry)
    {
        var parts = _parts.Select(p =>
        {
            if (p.Value is null) return () => p.Plain;
            if (p.Name is not null && registry.TryGet(p.Name, out var variable) && variable!.Kind == VariableKind.Text) return () => variable.Text ?? "";
            var read = p.Value.Bind(registry);
            return (Func<string>)(() => Write(read(), p.Format));
        }).ToArray();
        return () => string.Concat(parts.Select(p => p()));
    }

    private static string Write(double value, string format)
    {
        if (format is "time" or "clock")
        {
            var time = TimeSpan.FromSeconds(Math.Clamp(value, 0, 1e6));
            return time.ToString(format == "time" ? @"hh\:mm\:ss" : @"hh\:mm", CultureInfo.InvariantCulture);
        }
        var digits = format.TrimStart('+');
        var text = value.ToString(digits, CultureInfo.InvariantCulture);
        if (text.TrimStart('-').All(c => c is '0' or '.')) text = text.TrimStart('-');
        return format.StartsWith('+') && value > 0 && text.Any(c => c is > '0' and <= '9') ? "+" + text : text;
    }
}
