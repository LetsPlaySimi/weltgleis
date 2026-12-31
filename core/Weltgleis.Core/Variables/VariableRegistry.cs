namespace Weltgleis.Core.Variables;

/// <summary>All variables by name. What is not registered here does not exist for the outside world.</summary>
public sealed class VariableRegistry
{
    private readonly SortedDictionary<string, Variable> _variables = new(StringComparer.Ordinal);

    public IEnumerable<Variable> All => _variables.Values;

    /// <summary>Somebody wanted to write a variable while it was locked. A display can say why nothing happens.</summary>
    public event Action<Variable>? Refused;

    public void Add(Variable variable)
    {
        if (!_variables.TryAdd(variable.Name, variable))
            throw new ArgumentException($"A variable named '{variable.Name}' already exists.");
        variable.Refused += () => Refused?.Invoke(variable);
    }

    public Variable this[string name] => _variables[name];

    public bool TryGet(string name, out Variable? variable) => _variables.TryGetValue(name, out variable);
}
