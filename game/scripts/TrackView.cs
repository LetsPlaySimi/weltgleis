using System;
using System.Linq;
using Godot;
using Weltgleis.Core.Track;

namespace Weltgleis.Game;

/// <summary>Picture of the hand-built test track with its stop boards.</summary>
public partial class TrackView : Node3D
{
    private const double Step = 2;

    public TrackView(TrackLayout track)
    {
        TrackMesh.AddScenery(this, flatGround: true);
        foreach (var path in new[] { track.Common, track.Main, track.Diverging })
        {
            var steps = (int)Math.Ceiling((path.To - path.From) / Step);
            foreach (var piece in TrackMesh.Compute(Enumerable.Range(0, steps + 1)
                .Select(i => path.PoseAt(Math.Min(path.From + i * (path.To - path.From) / steps, path.To - 1e-6)))
                .ToList(), toFlatGround: true)) TrackMesh.Add(this, piece);
        }
        foreach (var (path, distance) in StopBoards(track))
            TrackMesh.StopBoard(this).Transform = Draw.ToTransform(path.PoseAt(distance));
    }

    private static (TrackPath Path, double Distance)[] StopBoards(TrackLayout t) =>
        [(t.Common, 600), (t.Common, t.SwitchPosition - 60), (t.Main, t.Main.To - 20), (t.Diverging, t.Diverging.To - 20)];

    /// <summary>The distance of the next stop board on the route that is currently set.</summary>
    public static double NextStop(TrackLayout track, double front)
    {
        var branch = track.SwitchDiverging ? track.Diverging : track.Main;
        var ahead = StopBoards(track)
            .Where(b => (b.Path == track.Common || b.Path == branch) && b.Distance > front - 20)
            .Select(b => b.Distance);
        return ahead.DefaultIfEmpty(branch.To - 20).Min();
    }
}
