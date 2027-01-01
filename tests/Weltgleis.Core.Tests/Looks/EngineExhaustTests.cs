using Weltgleis.Core.Looks;
using Weltgleis.Core.Simulation;

namespace Weltgleis.Core.Tests.Looks;

public class EngineExhaustTests
{
    private const double Frame = 1 / 60.0; // s

    private static EngineExhaust Seen(bool running, double load = 0)
    {
        var exhaust = new EngineExhaust();
        exhaust.Advance(Frame, running, load);
        return exhaust;
    }

    /// <summary>The soot of each picture while an engine goes on.</summary>
    private static List<double> Run(EngineExhaust exhaust, double seconds, bool running, Func<double, double> load)
    {
        var soot = new List<double>();
        for (var t = 0.0; t < seconds; t += Frame)
        {
            exhaust.Advance(Frame, running, load(t));
            soot.Add(exhaust.Soot);
        }
        return soot;
    }

    [Fact]
    public void Starting_gives_one_short_puff_and_then_only_hot_air()
    {
        var exhaust = Seen(running: false);
        Assert.Equal((0, 0), (exhaust.Soot, exhaust.Heat));
        var soot = Run(exhaust, 30, true, _ => 0);
        Assert.True(soot.Max() > 0.8);
        Assert.InRange(soot.FindLastIndex(s => s > 0) * Frame, 0.5, 1.5);
        Assert.InRange(exhaust.Heat, 0.2, 0.4);
    }

    [Fact]
    public void It_puffs_again_only_when_it_is_started_again()
    {
        var exhaust = Seen(running: false);
        Run(exhaust, 30, true, _ => 0);
        Assert.Equal(0, Run(exhaust, 60, true, _ => 0).Max());
        Assert.Equal(0, Run(exhaust, 60, false, _ => 0).Max());
        Assert.InRange(exhaust.Heat, 0, 0.01);
        Assert.True(Run(exhaust, 5, true, _ => 0).Max() > 0.8);
    }

    [Fact]
    public void An_engine_that_already_runs_does_not_puff()
    {
        var exhaust = Seen(running: true);
        Assert.Equal(0, exhaust.Soot);
        Assert.True(exhaust.Heat > 0.2);
        Assert.Equal(0, Run(exhaust, 5, true, _ => 0).Max());
    }

    [Fact]
    public void It_is_clean_at_full_power_and_hotter_than_at_idle()
    {
        var exhaust = Seen(running: true);
        var idle = exhaust.Heat;
        Assert.Equal(0, Run(exhaust, 60, true, t => Math.Min(t / 10, 1)).Max());
        Assert.InRange(exhaust.Heat, 2 * idle, 1);
    }

    [Fact]
    public void Power_that_comes_at_once_gives_a_faint_hint()
    {
        var soot = Run(Seen(running: true), 20, true, _ => 1);
        Assert.InRange(soot.Max(), 0.05, 0.15);
        Assert.InRange(soot.FindLastIndex(s => s > 0) * Frame, 0.5, 3);
    }

    [Fact]
    public void A_usual_departure_stays_clean()
    {
        var train = TestTrains.Train(null, [TestTrains.Diesel, .. Enumerable.Repeat(TestTrains.Coach, 5)]);
        var exhaust = Seen(running: true);
        train.Controls.Reverser = 1;
        train.Controls.CombinedLever = 1;
        for (var i = 0; i < 120 * 50; i++)
        {
            train.Advance(0.02);
            exhaust.Advance(0.02, train.Controls.Key == DriverKey.On, TrainEffects.LoadOf(train.Vehicles[0], train.Speed));
            Assert.Equal(0, exhaust.Soot);
        }
        Assert.True(exhaust.Heat > 0.9);
    }
}
