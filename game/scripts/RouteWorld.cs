using System.Collections.Generic;
using System.Linq;
using Weltgleis.Core.Network;
using Weltgleis.Core.Terrain;
using Weltgleis.Geo.Packs;

namespace Weltgleis.Game;

/// <summary>A route as it was generated, the packs that are laid over it, and the result.</summary>
internal sealed class RouteWorld
{
    private readonly LayeredRoute _generated;

    private RouteWorld(LayeredRoute generated, IReadOnlyList<Pack> packs, LayeredRoute layered, TrackGraph graph) =>
        (_generated, Packs, Layered, Graph) = (generated, packs, layered, graph);

    public IReadOnlyList<Pack> Packs { get; }
    public LayeredRoute Layered { get; }
    public TrackGraph Graph { get; }
    public NetworkData Network => Layered.Network;

    /// <summary>Takes seconds; meant for the background.</summary>
    public static RouteWorld Open(NetworkData network, TerrainGrid terrain, Scenery scenery, IReadOnlyList<Pack> packs)
    {
        var layered = PackLayer.Apply(network, terrain, scenery, packs.Select(p => p.Changes).ToList());
        return new(new(network, terrain, scenery), packs, layered, new TrackGraph(layered.Network));
    }

    /// <summary>The same route with other packs. The track is not computed again.</summary>
    public RouteWorld With(IReadOnlyList<Pack> packs)
    {
        var layered = PackLayer.Apply(_generated.Network, _generated.Terrain, _generated.Scenery, packs.Select(p => p.Changes).ToList());
        return new(_generated, packs, layered, Graph.With(layered.Network));
    }
}
