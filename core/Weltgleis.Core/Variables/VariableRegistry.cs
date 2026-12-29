namespace Weltgleis.Core.Variables;

/// <summary>All variables by name. What is not registered here does not exist for the outside world.</summary>
public sealed class VariableRegistry
{
    private readonly SortedDictionary<string, Variable> _variables = new(StringComparer.Ordinal);

    public IEnumerable<Variable> All => _variables.Values;

    public void Add(Variable variable)
    {
        if (!_variables.TryAdd(variable.Name, variable))
            throw new ArgumentException($"A variable named '{variable.Name}' already exists.");
    }

    public Variable this[string name] => _variables[name];

    public bool TryGet(string name, out Variable? variable) => _variables.TryGetValue(name, out variable);
}
