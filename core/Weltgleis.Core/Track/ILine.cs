using Weltgleis.Core.Simulation;

namespace Weltgleis.Core.Track;

/// <summary>A line a train runs on, with the place of every distance in the world.</summary>
public interface ILine : ITrackProfile
{
    TrackPose PoseAt(double distance);
}
