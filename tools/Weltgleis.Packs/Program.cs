using Weltgleis.Geo.Packs;

// Checks scenery packs and makes the files that the game downloads. weltgleis-world runs it for every change.
//   check <folder>          one pack, or a folder with several of them
//   build <folder> <output> an archive for each pack, and the index

switch (args)
{
    case ["check", var folder] when Directory.Exists(folder): return Check(folder) ? 0 : 1;
    case ["build", var folder, var output] when Directory.Exists(folder):
        if (!Check(folder)) return 1;
        Directory.CreateDirectory(output);
        var index = PackIndex.Build(folder, output);
        Console.WriteLine($"{index.Packs.Length} packs, {index.Packs.Sum(p => p.Size) / 1e6:0.0} MB");
        return 0;
    default:
        Console.Error.WriteLine("Usage: check <folder> | build <folder with packs> <output folder>");
        return 2;
}

static bool Check(string folder)
{
    var single = File.Exists(Path.Combine(folder, "pack.json"));
    var good = true;
    foreach (var pack in single ? [folder] : Directory.GetDirectories(folder).Order(StringComparer.Ordinal).ToArray())
    {
        var problems = new DirectoryInfo(pack).LinkTarget is null ? PackChecker.Check(pack) : ["This is a link."];
        Console.WriteLine($"{Path.GetFileName(Path.TrimEndingDirectorySeparator(pack))}: {(problems.Count == 0 ? "fine" : "")}");
        foreach (var problem in problems) Console.WriteLine($"  {problem}");
        good &= problems.Count == 0;
    }
    if (single) return good;
    // Something that lies beside the packs would silently be left out.
    foreach (var file in Directory.GetFiles(folder))
    {
        Console.WriteLine($"{Path.GetFileName(file)}: only folders with packs belong here");
        good = false;
    }
    return good;
}
