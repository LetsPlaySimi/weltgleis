using Weltgleis.Core.Network;

namespace Weltgleis.Core.Terrain;

/// <summary>What a stroke of the brush does to the ground.</summary>
public enum GroundTool
{
    /// <summary>Raises the ground by an amount, or lowers it if that is negative.</summary>
    Raise,
    /// <summary>Brings the ground to a height above sea level.</summary>
    Level,
    Smooth,
    /// <summary>Makes water with its surface at a height above sea level. Raising the ground removes it again.</summary>
    Water,
    /// <summary>Changes only what grows there.</summary>
    Cover,
}

/// <summary>A round stroke. Full strength reaches over the inner half of the radius and fades out from there.</summary>
/// <param name="Amount">Metres, see <see cref="GroundTool"/>.</param>
public readonly record struct GroundEdit(GroundTool Tool, Point At, double Radius, double Amount, LandCover Cover = LandCover.Unknown);

/// <summary>What the generated landscape has that can be taken away.</summary>
public enum ClearKind { Trees, Buildings, Roads, Platforms, Walls }

/// <summary>Takes away all things of a kind inside a circle.</summary>
public readonly record struct Clearing(ClearKind Kind, Point At, double Radius);

/// <summary>Hand-made changes to a generated landscape. The originals stay as they are.</summary>
public static class LandscapeEdits
{
    private const double RoadStep = 4; // m, how finely roads are cut at the edge of a clearing

    /// <summary>The strength of a stroke at a distance from its middle, from 0 to 1.</summary>
    public static double Strength(double distance, double radius)
    {
        var t = Math.Clamp(2 - 2 * distance / Math.Max(radius, 1e-6), 0, 1);
        return t * t * (3 - 2 * t);
    }

    /// <param name="treeless">Circles in which no trees stand, for example around placed objects.</param>
    /// <param name="roads">Roads in addition to those on the map.</param>
    public static Scenery Apply(this Scenery scenery, IReadOnlyList<GroundEdit> ground, IReadOnlyList<Clearing> clearings,
        IEnumerable<(Point At, double Radius)> treeless, IEnumerable<Road> roads)
    {
        var none = (IEnumerable<Clearing> of, Point at) => !of.Any(c => (c.At - at).Length <= c.Radius);
        IReadOnlyList<Clearing> Of(ClearKind kind) => clearings.Where(c => c.Kind == kind).ToList();
        var (buildings, roadless, platforms) = (Of(ClearKind.Buildings), Of(ClearKind.Roads), Of(ClearKind.Platforms));
        return scenery.Paint(ground) with
        {
            Buildings = buildings.Count == 0 ? scenery.Buildings : scenery.Buildings.Where(b => none(buildings, new(b.X, b.Z))).ToList(),
            Roads = [.. roadless.Count == 0 ? scenery.Roads : scenery.Roads.SelectMany(r => Cut(r, roadless)), .. roads],
            Platforms = platforms.Count == 0 ? scenery.Platforms
                : scenery.Platforms.Where(p => p.Left.Zip(p.Right, (l, r) => (l + r) * 0.5).All(m => none(platforms, m))).ToList(),
            Treeless = [.. scenery.Treeless, .. Of(ClearKind.Trees).Select(c => (c.At, c.Radius)), .. treeless],
        };
    }

    private static IEnumerable<Road> Cut(Road road, IReadOnlyList<Clearing> clearings)
    {
        // Most roads are nowhere near.
        bool Reaches(Clearing c)
        {
            for (var i = 1; i < road.Course.Count; i++)
                if (DistanceTo(road.Course[i - 1], road.Course[i], c.At) <= c.Radius) return true;
            return false;
        }
        var near = clearings.Where(Reaches).ToList();
        if (near.Count == 0)
        {
            yield return road;
            yield break;
        }
        // Half a bridge would hang in the air.
        if (road.Bridge) yield break;
        var piece = new List<Point>();
        foreach (var at in Fine(road.Course))
        {
            if (near.All(c => (c.At - at).Length > c.Radius))
            {
                piece.Add(at);
                continue;
            }
            if (piece.Count > 1) yield return road with { Course = piece };
            piece = [];
        }
        if (piece.Count > 1) yield return road with { Course = piece };
    }

    private static IEnumerable<Point> Fine(IReadOnlyList<Point> course)
    {
        yield return course[0];
        for (var i = 1; i < course.Count; i++)
        {
            var steps = Math.Max(1, (int)Math.Ceiling((course[i] - course[i - 1]).Length / RoadStep));
            for (var k = 1; k <= steps; k++) yield return course[i - 1] + (course[i] - course[i - 1]) * ((double)k / steps);
        }
    }

    /// <summary>From a place to the nearest point between a and b.</summary>
    public static double DistanceTo(Point a, Point b, Point at)
    {
        var (d, from) = (b - a, at - a);
        var t = Math.Clamp((from.X * d.X + from.Z * d.Z) / Math.Max(d.X * d.X + d.Z * d.Z, 1e-9), 0, 1);
        return (from - d * t).Length;
    }

    /// <summary>Leaves out the parts of retaining walls inside the clearings.</summary>
    public static WallData[]? Apply(WallData[]? walls, IReadOnlyList<Clearing> clearings)
    {
        var holes = clearings.Where(c => c.Kind == ClearKind.Walls).ToList();
        if (walls is null || holes.Count == 0) return walls;
        var left = new List<WallData>();
        foreach (var wall in walls)
        {
            var piece = new List<double[]>();
            void Finish()
            {
                if (piece.Count > 1) left.Add(wall with { Points = [.. piece] });
                piece = [];
            }
            foreach (var p in wall.Points)
                if (holes.Any(c => (c.At - new Point(p[0], p[1])).Length <= c.Radius)) Finish();
                else piece.Add(p);
            Finish();
        }
        return [.. left];
    }
}
