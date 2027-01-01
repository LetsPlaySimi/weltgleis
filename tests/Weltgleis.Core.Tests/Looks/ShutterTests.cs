using Weltgleis.Core.Looks;

namespace Weltgleis.Core.Tests.Looks;

public class ShutterTests
{
    private const double Width = 1920;

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    [InlineData(120)]
    [InlineData(-120)]
    public void Up_to_120_km_per_hour_there_is_no_blur(double speed) => Assert.False(Shutter.Of(100, speed / 3.6).IsOpen);

    [Theory]
    [InlineData(121)]
    [InlineData(160)]
    [InlineData(-160)]
    public void Above_there_is_some(double speed) => Assert.True(Shutter.Of(25, speed / 3.6).IsOpen);

    [Fact]
    public void It_sets_in_gently()
    {
        Assert.InRange(Shutter.Of(100, 121 / 3.6).Longest * Width, 0, 0.2);
        Assert.InRange(Shutter.Of(100, 130 / 3.6).Longest * Width, 0.5, 2);
    }

    [Fact]
    public void Faster_and_a_higher_setting_blur_more_but_never_much()
    {
        var bySpeed = new[] { 120, 130, 160, 200 }.Select(v => Shutter.Of(100, v / 3.6)).ToArray();
        var bySetting = new[] { 0, 25, 50, 75, 100 }.Select(p => Shutter.Of(p, 160 / 3.6)).ToArray();
        foreach (var row in new[] { bySpeed, bySetting })
            foreach (var (less, more) in row.Zip(row.Skip(1)))
            {
                Assert.True(more.Way > less.Way);
                Assert.True(more.Longest > less.Longest);
            }
        // The first version allowed 22 pixels at 25 %.
        Assert.InRange(Shutter.Of(100, 300 / 3.6).Longest * Width, 1, 10);
    }

    [Fact]
    public void Off_is_off() => Assert.False(Shutter.Of(0, 200 / 3.6).IsOpen);
}
