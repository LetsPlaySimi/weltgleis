using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Weltgleis.Core.Network;
using Weltgleis.Core.Simulation;
using Weltgleis.Core.Terrain;
using Weltgleis.Core.Track;

namespace Weltgleis.Game;

/// <summary>Picture of an imported network: all its track, station names and the stop board at the destination.</summary>
public partial class NetworkView : Node3D
{
    public NetworkView(RouteLine line, TrainSimulation train, TerrainGrid terrain)
    {
        TrackMesh.AddScenery(this, flatGround: false);
        var shaper = new TerrainShaper(terrain, line.Graph);
        var start = line.PoseAt(train.Position);
        AddChild(new TerrainView(terrain, shaper, line.Graph, new Vector3((float)start.X, 0, (float)start.Z)));
        AddChild(new BridgeView(line.Graph, shaper));
        AddChild(new TunnelView(line.Graph, shaper));
        AddChild(new WallView(line.Graph.Data.Walls ?? [], line.Graph.Data.OriginHeight));
        foreach (var chain in line.Graph.Chains())
            TrackMesh.AddPath(this, Poses(line.Graph, chain), toFlatGround: false);
        AddChild(new CatenaryView(Catenary.Build(line.Graph)));

        foreach (var station in line.Graph.Data.Stations)
            AddChild(new Label3D
            {
                Text = station.Name,
                Position = new Vector3((float)station.X, (float)shaper.Height(station.X, station.Z) + 14, (float)station.Z),
                FontSize = 96,
                PixelSize = 0.04f,
                Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            });

        var board = TrackMesh.StopBoard(this);
        void Place() => board.Transform = Draw.ToTransform(line.PoseAt(line.Destination + train.Length / 2));
        Place();
        line.Changed += Place;
    }

    private static List<TrackPose> Poses(TrackGraph graph, List<int> chain) => chain.Select((point, i) =>
    {
        var d = graph[chain[Math.Min(i + 1, chain.Count - 1)]] - graph[chain[Math.Max(i - 1, 0)]];
        var (before, after) = (chain[Math.Max(i - 1, 0)], chain[Math.Min(i + 1, chain.Count - 1)]);
        var gradient = (graph.Height(after) - graph.Height(before)) / Math.Max(d.Length, 1e-9);
        return new TrackPose(graph[point].X, graph.Height(point), graph[point].Z, Math.Atan2(-d.X, -d.Z), gradient);
    }).ToList();
}
