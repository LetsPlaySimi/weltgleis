using Weltgleis.Core.Network;
using Weltgleis.Geo;

if (args.Length != 5)
{
    Console.Error.WriteLine("Usage: <overpass.json> <route.json> <route name> <from station> <to station>");
    return 1;
}

var data = OsmImporter.Import(File.ReadAllText(args[0]), args[2], args[3], args[4]);
var line = RouteLine.Between(new TrackGraph(data));
File.WriteAllText(args[1], data.ToJson());
Console.WriteLine($"{data.Ways.Length} ways, {data.Nodes.Length} nodes, {data.Stations.Length} stations.");
Console.WriteLine($"Route {args[3]} - {args[4]}: {(line.Destination - line.Origin) / 1000:F2} km.");
return 0;
