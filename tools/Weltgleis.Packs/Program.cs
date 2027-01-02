using Weltgleis.Protection.Germany;
using Weltgleis.Geo.Packs;
using Weltgleis.Geo.Trains;

// Checks scenery packs and vehicles and makes the files that the game downloads. weltgleis-world and weltgleis-trains
// run it for every change.
//   check <folder>                 one pack, or a folder with several of them
//   build <folder> <output>        an archive for each pack, and the index
//   check-trains <folder>          one vehicle, or a folder with several of them
//   build-trains <folder> <output> an archive for each vehicle and each livery, and the index

//   variables                      everything that a cab can show or set

switch (args)
{
    case ["check", var folder] when Directory.Exists(folder): return Check(folder, PackInfo.FileName, PackChecker.Check) ? 0 : 1;
    case ["check-trains", var folder] when Directory.Exists(folder): return Check(folder, VehicleInfo.FileName, TrainChecker.Check) ? 0 : 1;
    case ["build", var folder, var output] when Directory.Exists(folder):
        if (!Check(folder, PackInfo.FileName, PackChecker.Check)) return 1;
        var packs = PackIndex.Build(folder, output).Packs;
        Console.WriteLine($"{packs.Length} packs, {packs.Sum(p => p.Size) / 1e6:0.0} MB");
        return 0;
    case ["build-trains", var folder, var output] when Directory.Exists(folder):
        if (!Check(folder, VehicleInfo.FileName, TrainChecker.Check)) return 1;
        var vehicles = TrainIndex.Build(folder, output).Vehicles;
        Console.WriteLine($"{vehicles.Length} vehicles in {vehicles.Sum(v => v.Liveries.Length)} liveries, {vehicles.Sum(v => v.Size + v.Liveries.Sum(l => l.Size)) / 1e6:0.0} MB");
        return 0;
    case ["variables"]:
        foreach (var v in GermanProtection.Example().All)
            Console.WriteLine($"{v.Name,-36} {v.Kind.ToString().ToLowerInvariant(),-8} {v.Unit,-9} {(v.IsWritable ? $"can be set, {v.Minimum:0.##} to {v.Maximum:0.##}" : "")}".TrimEnd());
        return 0;
    default:
        Console.Error.WriteLine("Usage: check[-trains] <folder> | build[-trains] <folder with packs or vehicles> <output folder> | variables");
        return 2;
}

static bool Check(string folder, string main, Func<string, IReadOnlyList<string>> check)
{
    var single = File.Exists(Path.Combine(folder, main));
    var good = true;
    foreach (var pack in single ? [folder] : Directory.GetDirectories(folder).Order(StringComparer.Ordinal).ToArray())
    {
        var problems = new DirectoryInfo(pack).LinkTarget is null ? check(pack) : ["This is a link."];
        Console.WriteLine($"{Path.GetFileName(Path.TrimEndingDirectorySeparator(pack))}: {(problems.Count == 0 ? "fine" : "")}");
        foreach (var problem in problems) Console.WriteLine($"  {problem}");
        good &= problems.Count == 0;
    }
    if (single) return good;
    // Something that lies beside the packs would silently be left out.
    foreach (var file in Directory.GetFiles(folder))
    {
        Console.WriteLine($"{Path.GetFileName(file)}: only folders belong here");
        good = false;
    }
    return good;
}
