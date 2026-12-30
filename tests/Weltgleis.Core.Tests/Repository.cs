namespace Weltgleis.Core.Tests;

/// <summary>For tests that read files of the repository.</summary>
internal static class Repository
{
    public static string Root { get; } = Find(new DirectoryInfo(AppContext.BaseDirectory));

    /// <summary>A real route, without the ending: Mönchengladbach Hbf to Rheydt Hbf.</summary>
    public static string Route { get; } = Path.Combine(Root, "tests", "Weltgleis.Core.Tests", "Routes", "de-moenchengladbach-rheydt");

    private static string Find(DirectoryInfo directory) =>
        File.Exists(Path.Combine(directory.FullName, "Weltgleis.slnx"))
            ? directory.FullName
            : Find(directory.Parent ?? throw new DirectoryNotFoundException("Weltgleis.slnx not found."));
}
