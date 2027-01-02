using Weltgleis.Core.Network;
using Weltgleis.Core.Simulation;
using Weltgleis.Core.Terrain;

namespace Weltgleis.Core.Timetables;

/// <summary>Where a train calls. Chosen are the stations that the route was made of.</summary>
public enum StopPattern { Chosen, Every, Free }

/// <summary>A stop as it is planned. Times are seconds since midnight of the day on which the drive began.</summary>
/// <param name="Place">Where the front of the train comes to a stand, along the line.</param>
/// <param name="Arrival">Null where the drive begins.</param>
/// <param name="Departure">Null where it ends.</param>
/// <param name="Sides">Where the platform is; none if the map has no platform there.</param>
public sealed record PlannedStop(string Name, double Place, double? Arrival, double? Departure, PlatformSides Sides);

/// <summary>Makes a timetable that suits the train: real running times with a little to spare, in full minutes.</summary>
public sealed class Timetable(RouteLine line, TrainSimulation train, IReadOnlyList<PlatformPiece> platforms, StopPattern pattern)
{
    // Timetables add a few per cent to the shortest running time, so that small delays can be made up. 3 to 7 % are usual on railways;
    // a player who does not know the line gets more (estimate).
    private const double Allowance = 1.1;
    private const double Dwell = 60;          // s from the arrival to the departure (estimate)
    private const double Preparation = 60;    // s at least before the first departure
    private const double Apart = 400;         // m, stations closer than this to another stop are left out: the map often has a place twice

    private const double Minute = 60;

    public static double NextMinute(double time) => Math.Ceiling(time / Minute - 1e-9) * Minute;

    /// <summary>Where the drive begins, with a departure soon.</summary>
    public PlannedStop Begin(double now) =>
        new(line.StationNear(train.Position - train.Length / 2), train.Position, null, NextMinute(now + Preparation), SidesAt(train.Position));

    /// <summary>The stops ahead of a place, if the train leaves it at a time.</summary>
    public IReadOnlyList<PlannedStop> Ahead(double from, double departure)
    {
        var end = line.Destination + train.Length / 2;
        if (end <= from) return [];
        var places = new List<(string Name, double Place, PlatformSides Sides, double Away, bool IsChosen)>();
        foreach (var (name, distance) in line.Stations)
        {
            var isChosen = line.Graph.Data.Via?.Contains(name) == true;
            if (pattern == StopPattern.Chosen && !isChosen) continue;
            var platform = PlatformFinder.Near(platforms, line, distance);
            // A station without a platform is one that only exists on the map, or only for freight.
            if (platform is null && !isChosen) continue;
            // In the middle of the platform. Of a train that is longer, the front stays at it.
            var place = platform is { } p ? Math.Min(p.Middle + train.Length / 2, p.To) : distance + train.Length / 2;
            if (place - from < Apart || end - place < Apart) continue;
            var away = platform is { } there ? Math.Abs(distance - there.Middle) : 0;
            if (places.Count > 0 && place - places[^1].Place < Apart)
            {
                // The same place under another name: the one that is nearer to the platform is right, unless the player chose the other.
                if (places[^1].IsChosen || !isChosen && away >= places[^1].Away) continue;
                places.RemoveAt(places.Count - 1);
            }
            places.Add((name, place, platform?.Sides ?? PlatformSides.None, away, isChosen));
        }
        places.Add((line.StationNear(line.Destination), end, SidesAt(end), 0, true));

        var (stops, last, time) = (new List<PlannedStop>(), from, departure);
        foreach (var (name, place, sides, _, _) in places)
        {
            var arrival = NextMinute(time + Allowance * RunningTime.Between(line, line.SpeedLimitAt, train, last, place));
            (last, time) = (place, arrival + Dwell);
            stops.Add(new(name, place, arrival, place == end ? null : time, sides));
        }
        return stops;
    }

    private PlatformSides SidesAt(double front) => PlatformFinder.Near(platforms, line, front - train.Length / 2)?.Sides ?? PlatformSides.None;
}
