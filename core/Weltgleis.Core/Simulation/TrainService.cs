using Weltgleis.Core.Variables;

namespace Weltgleis.Core.Simulation;

/// <summary>What the signs of a train say about it.</summary>
/// <param name="Line">Such as "RE6". May be empty.</param>
/// <param name="Destination">Empty for the last station of the route.</param>
public sealed record TrainService(string Line = "", string Destination = "")
{
    public const int LongestLine = 12, LongestDestination = 60;

    /// <summary>Without spaces around it, line breaks and the like, and no longer than allowed.</summary>
    public TrainService Tidy() => new(Clean(Line, LongestLine), Clean(Destination, LongestDestination));

    private static string Clean(string? text, int longest)
    {
        var clean = string.Concat((text ?? "").Where(c => !char.IsControl(c))).Trim();
        return clean.Length <= longest ? clean : clean[..longest].Trim();
    }

    /// <param name="lastStation">The name of the station where the route ends now. It can change while driving.</param>
    public void Register(VariableRegistry registry, Func<string> lastStation)
    {
        registry.Add(new Variable("train.line", () => Line));
        registry.Add(new Variable("train.destination", () => Destination.Length > 0 ? Destination : lastStation()));
    }
}
