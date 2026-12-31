using Weltgleis.Core.Looks;

namespace Weltgleis.Core.Tests.Looks;

public class ShutterTests
{
    [Theory]
    [InlineData(25)]
    [InlineData(50)]
    [InlineData(100)]
    public void The_blur_does_not_depend_on_the_number_of_pictures(int percent)
    {
        const double speed = 0.8; // widths of the picture for each second
        double Way(double pictures) => speed / pictures * Shutter.Of(percent).Share(1 / pictures);
        Assert.Equal(Way(30), Way(100), 9);
        Assert.Equal(speed * Shutter.Of(percent).Exposure, Way(30), 9);
    }

    [Fact]
    public void Every_step_blurs_more_and_has_a_wider_limit()
    {
        var steps = new[] { 25, 50, 75, 100 }.Select(Shutter.Of).ToArray();
        foreach (var (less, more) in steps.Zip(steps.Skip(1)))
        {
            Assert.True(more.Exposure > less.Exposure);
            Assert.True(more.Longest > less.Longest);
            Assert.True(more.LongestTurn > less.LongestTurn);
        }
    }

    [Fact]
    public void Looking_around_at_a_quarter_blurs_no_more_than_a_few_pixels()
    {
        const double width = 1920;
        Assert.InRange(Shutter.Of(25).LongestTurn * width, 1, 6);
    }

    [Fact]
    public void Off_blurs_nothing_and_a_stalled_picture_not_much()
    {
        Assert.Equal(0, Shutter.Of(0).Share(0.016));
        Assert.True(Shutter.Of(100).Share(5) <= Shutter.Of(100).Share(0.1));
        Assert.True(double.IsFinite(Shutter.Of(100).Share(0)));
    }
}
