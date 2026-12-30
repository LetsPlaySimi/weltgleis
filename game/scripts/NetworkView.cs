using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Weltgleis.Core.Network;
using Weltgleis.Core.Terrain;
using Weltgleis.Core.Track;

namespace Weltgleis.Game;

/// <summary>
/// Picture of an imported network: all its track, the landscape and the station names. It is made in two parts, so
/// that a loading screen can move meanwhile: the computing in the background, the nodes step by step.
/// </summary>
public partial class NetworkView : Node3D
{
    /// <summary>Everything that could be computed beforehand.</summary>
    internal sealed class Plan
    {
        public required TrackGraph Graph { get; init; }
        public required TerrainShaper Shaper { get; init; }
        public required TerrainView.Plan Terrain { get; init; }
        public required IReadOnlyList<TrackPiece> Track { get; init; }
        public required CatenaryLayout Catenary { get; init; }
        public required RoadLayout Roads { get; init; }
        public required IReadOnlyList<PlatformPiece> Platforms { get; init; }
    }

    private TerrainView? _terrain;

    /// <summary>The platforms as they are drawn, for what stands on them.</summary>
    internal IReadOnlyList<PlatformPiece> Platforms { get; private set; } = [];

    /// <summary>Takes seconds; meant for the background.</summary>
    /// <param name="start">Where the landscape has to be ready first.</param>
    /// <param name="progress">Told how far it is, from 0 to 1.</param>
    internal static Plan Prepare(TrackGraph graph, TerrainGrid grid, Scenery scenery, Point start, Action<double> progress)
    {
        var shaper = new TerrainShaper(grid, graph);
        var roads = new RoadLayout(scenery.Roads, graph, shaper.Height, shaper.Ground);
        progress(0.2);
        var terrain = TerrainView.Prepare(grid, shaper, new Planting(scenery, graph, roads), graph, new Vector3((float)start.X, 0, (float)start.Z));
        progress(0.5);
        var track = graph.Chains().ToList().AsParallel().AsOrdered()
            .SelectMany(chain => TrackMesh.Compute(Poses(graph, chain), toFlatGround: false)).ToList();
        progress(0.8);
        var catenary = Catenary.Build(graph);
        progress(1);
        return new Plan
        {
            Graph = graph,
            Shaper = shaper,
            Terrain = terrain,
            Track = track,
            Catenary = catenary,
            Roads = roads,
            Platforms = PlatformLayout.Build(scenery.Platforms, graph)
        };
    }

    /// <summary>Makes the nodes. Each step takes some milliseconds and returns how far it is, from 0 to 1.</summary>
    internal IEnumerable<double> Build(Plan plan)
    {
        var graph = plan.Graph;
        TrackMesh.AddScenery(this, flatGround: false);
        AddChild(_terrain = new TerrainView(plan.Terrain));
        foreach (var step in _terrain.BuildFirst()) yield return 0.3 * step;
        AddChild(new BridgeView(graph, plan.Shaper));
        yield return 0.35;
        AddChild(new TunnelView(graph, plan.Shaper));
        yield return 0.4;
        AddChild(new CrossingRoadView(graph, plan.Shaper));
        AddChild(new RoadBridgeView(plan.Roads, plan.Shaper));
        yield return 0.45;
        Platforms = plan.Platforms;
        AddChild(new StationView(plan.Platforms, Library.LoadStationStyles()));
        AddChild(new WallView(graph.Data.Walls ?? [], graph.Data.OriginHeight));
        yield return 0.5;
        for (var i = 0; i < plan.Track.Count; i++)
        {
            TrackMesh.Add(this, plan.Track[i]);
            yield return 0.5 + 0.35 * i / plan.Track.Count;
        }
        var catenary = new CatenaryView();
        AddChild(catenary);
        foreach (var step in catenary.Build(plan.Catenary)) yield return 0.85 + 0.15 * step;

        foreach (var station in graph.Data.Stations)
            AddChild(new Label3D
            {
                Text = station.Name,
                Position = new Vector3((float)station.X, (float)plan.Shaper.Height(station.X, station.Z) + 14, (float)station.Z),
                FontSize = 96,
                PixelSize = 0.04f,
                Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            });
        yield return 1;
    }

    /// <summary>Ends the work that still goes on in the background, when the route is left.</summary>
    public void Stop() => _terrain?.Stop();

    private static List<TrackPose> Poses(TrackGraph graph, List<int> chain) => chain.Select((point, i) =>
    {
        var d = graph[chain[Math.Min(i + 1, chain.Count - 1)]] - graph[chain[Math.Max(i - 1, 0)]];
        var (before, after) = (chain[Math.Max(i - 1, 0)], chain[Math.Min(i + 1, chain.Count - 1)]);
        var gradient = (graph.Height(after) - graph.Height(before)) / Math.Max(d.Length, 1e-9);
        return new TrackPose(graph[point].X, graph.Height(point), graph[point].Z, Math.Atan2(-d.X, -d.Z), gradient);
    }).ToList();
}
