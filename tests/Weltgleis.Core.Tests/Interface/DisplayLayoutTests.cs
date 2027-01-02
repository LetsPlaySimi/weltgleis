using Weltgleis.Core.Interface;

namespace Weltgleis.Core.Tests.Interface;

public class DisplayLayoutTests
{
    [Theory]
    [InlineData(0, 160)]
    [InlineData(40, 80)]
    [InlineData(120, 120)]
    [InlineData(140.0000001, 140)]
    [InlineData(230, 240)]
    public void TheSpeedometerEndsAtAFigure(double fastest, double last) => Assert.Equal(last, DisplayLayout.LastFigure(fastest));

    [Theory]
    [InlineData(-30, 0)]
    [InlineData(0, 0)]
    [InlineData(1000, 0.5)]
    [InlineData(4000, 1)]
    [InlineData(90000, 1)]
    public void NearThingsGetMoreRoom(double distance, double place) => Assert.Equal(place, DisplayLayout.Along(distance), 9);

    [Theory]
    [InlineData(-3, "-3 m")]
    [InlineData(-0.2, "0 m")]
    [InlineData(99.4, "99 m")]
    [InlineData(99.6, "100 m")]
    [InlineData(624, "620 m")]
    [InlineData(996, "1.0 km")]
    [InlineData(2350, "2.4 km")]
    [InlineData(99960, "100 km")]
    public void DistancesAreShort(double metres, string text) => Assert.Equal(text, DisplayLayout.Write(metres));

    [Fact]
    public void ThingsCloseTogetherMoveApart()
    {
        double[] places = [100, 110, 400];
        DisplayLayout.Spread(places, 60, 50, 500);
        Assert.Equal([100, 160, 400], places);
    }

    [Fact]
    public void ThingsAtTheEndMakeRoomBackwards()
    {
        double[] places = [490, 500, 500];
        DisplayLayout.Spread(places, 60, 50, 500);
        Assert.Equal([380, 440, 500], places);
    }

    [Fact]
    public void NothingIsFine()
    {
        double[] places = [];
        DisplayLayout.Spread(places, 60, 50, 500);
        Assert.Empty(places);
    }
}
