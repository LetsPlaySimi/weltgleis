namespace Weltgleis.Core.Tests;

/// <summary>For tests that read files of the repository.</summary>
internal static class Repository
{
    public static string Root { get; } = Find(new DirectoryInfo(AppContext.BaseDirectory));

    private static string Find(DirectoryInfo directory) =>
        File.Exists(Path.Combine(directory.FullName, "Weltgleis.slnx"))
            ? directory.FullName
            : Find(directory.Parent ?? throw new DirectoryNotFoundException("Weltgleis.slnx not found."));
}
