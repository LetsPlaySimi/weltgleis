using Weltgleis.Core.Looks;

namespace Weltgleis.Core.Tests.Looks;

public class PantographArcsTests
{
    private const double Frame = 1 / 60.0; // s

    /// <summary>When arcs begin in a number of hours under a wire without gaps, in s, and how strong the strongest was.</summary>
    private static (List<double> Times, double Strongest) Ride(double hours, double speed, double power, bool follows = false, double step = Frame, int seed = 1)
    {
        var arcs = new PantographArcs(new Random(seed));
        var (times, strongest, burning) = (new List<double>(), 0.0, false);
        for (var i = 0; i * step < hours * 3600; i++)
        {
            arcs.Advance(step, speed, power, wired: true, follows);
            if (arcs.Strength > 0 && !burning) times.Add(i * step);
            burning = arcs.Strength > 0;
            strongest = Math.Max(strongest, arcs.Strength);
        }
        return (times, strongest);
    }

    [Fact]
    public void At_the_measured_speed_there_are_as_many_as_were_measured()
    {
        // 6 on 120 km at 250 km/h with 108 A under 25 kV, so 12.5 in an hour.
        Assert.InRange(Ride(40, 250 / 3.6, 2.7e6).Times.Count / 40.0, 11, 14);
    }

    [Fact]
    public void In_usual_service_minutes_pass_between_them()
    {
        // A locomotive with all it has at 200 km/h, and a train that keeps 140 km/h.
        Assert.InRange(3600 * 40 / Ride(40, 200 / 3.6, 6.4e6).Times.Count, 180, 300);
        Assert.InRange(3600 * 200.0 / Ride(200, 140 / 3.6, 1.5e6).Times.Count, 1200, 2400);
    }

    [Fact]
    public void They_are_weak_and_short_on_a_good_wire()
    {
        Assert.InRange(Ride(10, 200 / 3.6, 6.4e6).Strongest, 0.1, 0.35);
        var arcs = new PantographArcs(new Random(3));
        var (longest, now) = (0, 0);
        for (var i = 0; i < 10 * 3600 * 100; i++)
        {
            arcs.Advance(0.01, 55, 6.4e6, wired: true);
            now = arcs.Strength > 0 ? now + 1 : 0;
            longest = Math.Max(longest, now);
        }
        Assert.InRange(longest, 1, 5);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(55, 0)]      // coasting
    [InlineData(55, 100e3)]  // only the lights
    [InlineData(0, 5e6)]
    public void Without_current_or_movement_there_is_none(double speed, double power) => Assert.Empty(Ride(20, speed, power).Times);

    [Fact]
    public void A_second_pantograph_meets_a_wire_that_still_swings()
    {
        var first = Ride(60, 50, 4e6).Times.Count;
        Assert.InRange(Ride(60, 50, 4e6, follows: true).Times.Count, 1.6 * first, 2.4 * first);
    }

    [Fact]
    public void The_same_numbers_give_the_same_arcs_whatever_the_pictures_take()
    {
        var (quick, slow) = (Ride(5, 55, 6e6).Times, Ride(5, 55, 6e6, step: 0.04).Times);
        Assert.Equal(quick.Count, slow.Count);
        Assert.All(quick.Zip(slow), t => Assert.Equal(t.First, t.Second, 0.1));
        Assert.NotEqual(quick, Ride(5, 55, 6e6, seed: 2).Times);
    }

    [Fact]
    public void A_wire_that_ends_under_load_gives_one_bright_arc()
    {
        var arcs = new PantographArcs(new Random(1));
        arcs.Advance(Frame, 30, 4e6, wired: true);
        Assert.Equal(0, arcs.Strength);
        var seconds = 0.0;
        // The motors fade only after the wire has ended.
        arcs.Advance(Frame, 30, 3.8e6, wired: false);
        Assert.Equal(1, arcs.Strength);
        for (; arcs.Strength > 0; seconds += Frame) arcs.Advance(Frame, 30, 3e6, wired: false);
        Assert.InRange(seconds, 0.07, 0.25);
        for (var i = 0; i < 600; i++)
        {
            // Neither later without a wire nor where it begins again, as the main switch is open.
            arcs.Advance(Frame, 30, 0, wired: i > 300);
            Assert.Equal(0, arcs.Strength);
        }
    }

    [Fact]
    public void A_driver_who_coasts_through_a_gap_sees_nothing()
    {
        var arcs = new PantographArcs(new Random(1));
        for (var i = 0; i < 600; i++)
        {
            arcs.Advance(Frame, 30, 0, wired: i is < 200 or > 400);
            Assert.Equal(0, arcs.Strength);
        }
    }

    [Fact]
    public void While_time_stands_still_nothing_begins()
    {
        var arcs = new PantographArcs(new Random(1));
        for (var i = 0; i < 100000; i++) arcs.Advance(0, 55, 6e6, wired: true);
        Assert.Equal(0, arcs.Strength);
    }
}
