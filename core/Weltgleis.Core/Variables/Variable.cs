namespace Weltgleis.Core.Variables;

public enum VariableKind { Number, Integer, Switch, Text }

/// <summary>
/// One named value of the simulation. Cab controls, displays, input devices and the API all use these.
/// Switches are 0 or 1. Texts can only be read; their value is 0.
/// </summary>
public sealed class Variable
{
    private readonly Func<double> _read;
    private readonly Action<double>? _write;
    private readonly Func<bool>? _unlocked;
    private readonly Func<string>? _text;

    public Variable(string name, VariableKind kind, string unit, Func<double> read,
        Action<double>? write = null, double minimum = double.MinValue, double maximum = double.MaxValue,
        Func<bool>? unlocked = null)
    {
        (Name, Kind, Unit, _read, _write, Minimum, Maximum) = (name, kind, unit, read, write, minimum, maximum);
        _unlocked = unlocked;
    }

    public Variable(string name, Func<string> text) : this(name, VariableKind.Text, "", () => 0) => _text = text;

    /// <summary>Somebody wanted to write it while it was locked.</summary>
    public event Action? Refused;

    public string Name { get; }
    public VariableKind Kind { get; }
    public string Unit { get; }
    public double Minimum { get; }
    public double Maximum { get; }
    public bool IsWritable => _write is not null;
    /// <summary>Whether it can be written now, or is locked.</summary>
    public bool CanWrite => _write is not null && _unlocked?.Invoke() != false;
    public double Value => _read();
    /// <summary>What a text says, or null for everything else.</summary>
    public string? Text => _text?.Invoke();

    /// <summary>Writes a value, limited to the valid range. Returns false if it cannot be written or is locked.</summary>
    public bool TryWrite(double value)
    {
        if (_write is null || !double.IsFinite(value)) return false;
        if (!CanWrite)
        {
            Refused?.Invoke();
            return false;
        }
        value = Math.Clamp(value, Minimum, Maximum);
        if (Kind != VariableKind.Number) value = Math.Round(value);
        _write(value);
        return true;
    }
}
