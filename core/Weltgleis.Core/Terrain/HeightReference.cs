using Weltgleis.Core.Network;

namespace Weltgleis.Core.Terrain;

/// <summary>
/// What the heights of placed things refer to: the ground or the nearest rails. Things on a platform refer to the rails,
/// so that they fit whichever terrain model a route was made with.
/// </summary>
public sealed class HeightReference
{
    private const double Reach = 60; // m to the next track, further away the ground counts
    private readonly TerrainShaper _shaper;
    private readonly TrackGraph _graph;
    private readonly TrackIndex _index;

    public HeightReference(TerrainShaper shaper, TrackGraph graph) : this(shaper, graph, new TrackIndex(graph)) { }

    private HeightReference(TerrainShaper shaper, TrackGraph graph, TrackIndex index) => (_shaper, _graph, _index) = (shaper, graph, index);

    /// <summary>The same track in a landscape that was changed.</summary>
    public HeightReference With(TerrainShaper shaper) => new(shaper, _graph, _index);

    public double Ground(Point at) => _shaper.Height(at.X, at.Z);

    /// <summary>Height of the nearest rails, or of the ground if there is no track near.</summary>
    public double Rails(Point at) => NearestTrack(at) is { } track && track.Distance <= Reach ? track.Height : Ground(at);

    /// <summary>The nearest track within 60 m: how far it is, how high, and its direction.</summary>
    public (double Distance, double Height, Point Direction)? NearestTrack(Point at)
    {
        (double Distance, double Height, Point Direction)? best = null;
        // Usually there is one close by; only otherwise it is worth looking further.
        foreach (var reach in new[] { 12, Reach })
        {
            foreach (var (a, b) in _index.Near(at, reach))
            {
                var (d, from) = (_graph[b] - _graph[a], at - _graph[a]);
                var t = Math.Clamp((from.X * d.X + from.Z * d.Z) / Math.Max(d.X * d.X + d.Z * d.Z, 1e-9), 0, 1);
                var distance = (from - d * t).Length;
                if (distance > reach || best is { } known && known.Distance <= distance) continue;
                best = (distance, _graph.Height(a) + (_graph.Height(b) - _graph.Height(a)) * t, d * (1 / Math.Max(d.Length, 1e-9)));
            }
            if (best is not null) return best;
        }
        return null;
    }
}
