using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Weltgleis.Core.Network;
using Weltgleis.Core.Simulation;
using Weltgleis.Core.Track;

namespace Weltgleis.Game;

/// <summary>Picture of an imported network: all its track, station names and the stop board at the destination.</summary>
public partial class NetworkView : Node3D
{
    public NetworkView(RouteLine line, TrainSimulation train)
    {
        TrackMesh.AddScenery(this);
        foreach (var chain in Chains(line.Graph))
            TrackMesh.AddPath(this, Poses(line.Graph, chain));

        foreach (var station in line.Graph.Data.Stations)
            AddChild(new Label3D
            {
                Text = station.Name,
                Position = new Vector3((float)station.X, 14, (float)station.Z),
                FontSize = 96,
                PixelSize = 0.04f,
                Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            });

        var board = TrackMesh.StopBoard(this);
        void Place() => board.Transform = Draw.ToTransform(line.PoseAt(line.Destination + train.Length / 2));
        Place();
        line.Changed += Place;
    }

    /// <summary>Covers every link once, with long stretches that run straight through switches.</summary>
    private static IEnumerable<List<int>> Chains(TrackGraph graph)
    {
        var done = new HashSet<(int, int)>();
        bool Take(int a, int b) => done.Add(a < b ? (a, b) : (b, a));

        for (var start = 0; start < graph.Count; start++)
        {
            foreach (var second in graph.Neighbours(start))
            {
                if (!Take(start, second)) continue;
                var chain = new List<int> { start, second };
                while (graph.Continuations(chain[^2], chain[^1]).Cast<int?>().FirstOrDefault() is { } next
                       && Take(chain[^1], next))
                    chain.Add(next);
                // And backwards from the start.
                chain.Reverse();
                while (graph.Continuations(chain[^2], chain[^1]).Cast<int?>().FirstOrDefault() is { } next
                       && Take(chain[^1], next))
                    chain.Add(next);
                yield return chain;
            }
        }
    }

    private static List<TrackPose> Poses(TrackGraph graph, List<int> chain) => chain.Select((point, i) =>
    {
        var d = graph[chain[Math.Min(i + 1, chain.Count - 1)]] - graph[chain[Math.Max(i - 1, 0)]];
        return new TrackPose(graph[point].X, 0, graph[point].Z, Math.Atan2(-d.X, -d.Z), 0);
    }).ToList();
}
