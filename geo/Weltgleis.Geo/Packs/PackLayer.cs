using Weltgleis.Core.Network;
using Weltgleis.Core.Terrain;

namespace Weltgleis.Geo.Packs;

/// <summary>A generated route with the changes of some packs on top.</summary>
public sealed record LayeredRoute(NetworkData Network, TerrainGrid Terrain, Scenery Scenery);

/// <summary>
/// Lays packs over a generated route. Packs hold degrees, routes local metres, so the same pack fits every route
/// through its area.
/// </summary>
public static class PackLayer
{
    /// <summary>The changes to the network alone, before a track graph is made of it. Later packs win.</summary>
    public static NetworkData Apply(NetworkData network, IEnumerable<PackChanges> packs)
    {
        foreach (var pack in packs)
        {
            if (pack.Signals.Count > 0) network = network.Apply(new NetworkOverrides { Signals = new(pack.Signals) });
            var added = pack.Objects.Where(o => o.Kind == ObjectCatalog.Signal && o.At is not null && Reaches(network, o.At)).Select(o => ToSignal(network, o)).ToList();
            if (added.Count > 0) network = network with { Signals = [.. network.Signals ?? [], .. added] };
            network = network with { Walls = LandscapeEdits.Apply(network.Walls, ToLocal(network, pack.Clear)) };
        }
        return network;
    }

    /// <summary>All changes together.</summary>
    /// <param name="network">Without the changes of the packs.</param>
    public static LayeredRoute Apply(NetworkData network, TerrainGrid terrain, Scenery scenery, IReadOnlyCollection<PackChanges> packs)
    {
        foreach (var pack in packs)
        {
            var ground = pack.Ground.Select(g => new GroundEdit(g.Tool, ToLocal(network, g.At), g.Radius, g.Amount, g.Cover)).ToList();
            terrain = terrain.Apply(ground);
            var roads = pack.Objects.Where(o => o is { Kind: "road", Points.Length: > 1 }).Select(o => new Road(
                o.Points!.Select(p => ToLocal(network, p)).ToList(), ObjectCatalog.Find("road")!.Number(o, ObjectField.Width), o.Surface ?? RoadSurface.Asphalt, false));
            scenery = scenery.Over(terrain).Apply(ground, ToLocal(network, pack.Clear), pack.Objects.SelectMany(o => Treeless(network, o)), roads);
        }
        return new(Apply(network, packs), terrain, scenery);
    }

    public static Point ToLocal(NetworkData network, double[] place) =>
        Projection.ToLocal(network.OriginLatitude, network.OriginLongitude, new(place[0], place[1]));

    /// <summary>Seven digits are a centimetre.</summary>
    public static double[] ToGeo(NetworkData network, Point at)
    {
        var geo = Projection.ToGeo(network.OriginLatitude, network.OriginLongitude, at);
        return [Math.Round(geo.Latitude, 7), Math.Round(geo.Longitude, 7)];
    }

    private static List<Clearing> ToLocal(NetworkData network, IEnumerable<PackClear> clear) =>
        clear.Select(c => new Clearing(c.What, ToLocal(network, c.At), c.Radius)).ToList();

    /// <summary>The number of an added signal: negative, because numbers on the map are not, and the same every time.</summary>
    public static long SignalId(PackObject signal) =>
        -1 - (long)Math.Round((signal.At![0] + 90) * 1e6) * 1_000_000_000 - (long)Math.Round((signal.At[1] + 180) * 1e6);

    /// <summary>The direction in which an object with a turn of 0 to 360 degrees points if it is a signal.</summary>
    public static Point Forward(double turn)
    {
        var (sin, cos) = Math.SinCos(turn * Math.PI / 180);
        return new(sin, -cos);
    }

    private static bool Reaches(NetworkData network, double[] at)
    {
        // Anything further away belongs to another line in the same pack.
        const double far = 200;
        var place = ToLocal(network, at);
        var nodes = network.Nodes.ToDictionary(n => n.Id, n => new Point(n.X, n.Z));
        return network.Ways.Any(w => w.Nodes.Zip(w.Nodes.Skip(1), (a, b) => LandscapeEdits.DistanceTo(nodes[a], nodes[b], place)).Any(d => d < far));
    }

    private static SignalData ToSignal(NetworkData network, PackObject signal)
    {
        var (at, forward) = (ToLocal(network, signal.At!), Forward(signal.Turn));
        return new SignalData
        {
            Id = SignalId(signal),
            X = at.X,
            Z = at.Z,
            Dx = forward.X,
            Dz = forward.Z,
            Ref = signal.Text,
            Tags = new(signal.Tags ?? []),
        };
    }

    /// <summary>Circles around an object in which no trees stand.</summary>
    private static IEnumerable<(Point, double)> Treeless(NetworkData network, PackObject thing)
    {
        if (ObjectCatalog.Find(thing.Kind) is not { Clearance: > 0 } kind) yield break;
        var reach = kind.Clearance + kind.Number(thing, ObjectField.Width) / 2;
        if (kind.Shape == ObjectShape.Point && thing.At is not null)
        {
            // A long building is covered by several circles.
            var at = ToLocal(network, thing.At);
            var (width, depth) = (kind.Number(thing, ObjectField.Width), kind.Number(thing, ObjectField.Depth));
            var (sin, cos) = Math.SinCos(thing.Turn * Math.PI / 180);
            var (along, across) = width > depth ? (new Point(cos, sin), depth) : (new Point(-sin, cos), width);
            var radius = across / 2 * Math.Sqrt(2) + kind.Clearance;
            var steps = Math.Max(0, (int)Math.Ceiling((Math.Max(width, depth) - across) / Math.Max(across, 1)));
            for (var i = 0; i <= steps; i++)
                yield return (at + along * ((Math.Max(width, depth) - across) * (steps == 0 ? 0 : (double)i / steps - 0.5)), radius);
            yield break;
        }
        if (kind.Shape != ObjectShape.Line || thing.Points is not { Length: > 1 } points) yield break;
        for (var i = 1; i < points.Length; i++)
        {
            var (a, b) = (ToLocal(network, points[i - 1]), ToLocal(network, points[i]));
            var steps = Math.Max(1, (int)Math.Ceiling((b - a).Length / Math.Max(reach, 1)));
            for (var k = 0; k <= steps; k++) yield return (a + (b - a) * ((double)k / steps), reach);
        }
    }
}
