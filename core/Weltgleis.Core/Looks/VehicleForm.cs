using System.Numerics;

namespace Weltgleis.Core.Looks;

/// <summary>
/// Where on a vehicle dirt collects. Nobody has to describe it: it is found in the faces of the model. Metres, with Y above the rails,
/// X to the right and Z along the vehicle, counted from its middle.
/// </summary>
/// <param name="SideLow">Lower edge of the walls. Below are the frame and the running gear.</param>
/// <param name="SideTop">Upper edge of the walls, where the roof begins.</param>
/// <param name="HalfWidth">From the middle to a wall.</param>
/// <param name="Floor">What people walk on inside, or the deck of an open wagon.</param>
public readonly record struct VehicleForm(double SideLow, double SideTop, double HalfWidth, double Floor)
{
    /// <summary>One face of the model with the direction it looks in.</summary>
    public readonly record struct Face(Vector3 A, Vector3 B, Vector3 C, Vector3 Normal);

    /// <summary>Where along the vehicle a pantograph touches the wire, or null if none is raised.</summary>
    public double? Contact { get; init; }

    /// <summary>For boxes, and for models without walls. Usual heights of a coach.</summary>
    public static VehicleForm Usual { get; } = new(1.3, 3.7, 1.45, 1.25);

    private const double Bin = 0.02, Highest = 6; // m
    // Between these heights only a raised pantograph can be. The wire hangs 5.5 m above the rails, see Catenary.ContactHeight.
    private const double ContactLow = 5.4, ContactHigh = 5.6;
    private const double LeastWidth = 0.9;        // m from the middle, where a wall can be
    private const double Bulge = 0.05;            // m by which a wall may be uneven
    // Shares of the wall that lie below and above the edges, so that a step or a handle does not count.
    private const double Below = 0.08, Above = 0.04;

    /// <param name="faces">Without the bogies.</param>
    public static VehicleForm Of(IEnumerable<Face> faces)
    {
        var count = (int)(Highest / Bin);
        var levels = new double[count];
        // The upright faces: how far from the middle they are, their lowest and highest place, and their area.
        var upright = new List<(double X, int From, int To, double Area)>();
        var distances = new double[count];
        // Area and place of what touches the wire, for each metre along the vehicle.
        var touching = new Dictionary<int, (double Area, double Sum)>();
        foreach (var (a, b, c, normal) in faces)
        {
            var area = Vector3.Cross(b - a, c - a).Length() / 2;
            if (!(area > 0)) continue;
            var middle = (a + b + c) / 3;
            if (middle.Y is > (float)ContactLow and < (float)ContactHigh)
            {
                var (there, sum) = touching.GetValueOrDefault((int)Math.Round(middle.Z));
                touching[(int)Math.Round(middle.Z)] = (there + area, sum + area * middle.Z);
            }
            if (Math.Abs(normal.X) > 0.9 && normal.X * middle.X > 0 && Math.Abs(middle.X) > LeastWidth)
            {
                upright.Add((Math.Abs(middle.X), BinOf(Math.Min(a.Y, Math.Min(b.Y, c.Y))), BinOf(Math.Max(a.Y, Math.Max(b.Y, c.Y))), area));
                distances[BinOf(Math.Abs(middle.X))] += area;
            }
            else if (normal.Y > 0.95) levels[BinOf(middle.Y)] += area;
        }
        double? contact = touching.Count == 0 ? null : touching.Values.MaxBy(t => t.Area) is var best ? best.Sum / best.Area : null;
        // The walls are where most of them are. Boxes under the frame lie further inside.
        var most = (Array.IndexOf(distances, distances.Max()) + 0.5) * Bin;
        var walls = new double[count];
        var (width, wall) = (0.0, 0.0);
        foreach (var (x, from, to, area) in upright)
        {
            if (Math.Abs(x - most) > Bulge) continue;
            // A wall may be one large face, so its area belongs to all heights that it covers.
            for (var i = from; i <= to; i++) walls[i] += area / (to - from + 1);
            width += area * x;
            wall += area;
        }
        if (wall < 1) return Usual with { Contact = contact };
        var (low, top) = (HeightAt(Below), HeightAt(1 - Above));
        // The floor is the largest level face between the frame and the height of a table.
        var floor = Usual.Floor;
        var largest = 0.0;
        for (var i = BinOf(low - 0.5); i <= BinOf(Math.Min(low + 1, top - 1)); i++)
            if (levels[i] > largest) (largest, floor) = (levels[i], (i + 0.5) * Bin);
        return new(low, top, width / wall, floor) { Contact = contact };

        int BinOf(double height) => Math.Clamp((int)(height / Bin), 0, count - 1);

        double HeightAt(double share)
        {
            var sum = 0.0;
            for (var i = 0; i < count; i++)
                if ((sum += walls[i]) >= share * wall) return (i + 0.5) * Bin;
            return Highest;
        }
    }
}
