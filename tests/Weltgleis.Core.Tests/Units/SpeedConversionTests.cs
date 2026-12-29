using Weltgleis.Core.Units;

namespace Weltgleis.Core.Tests.Units;

public class SpeedConversionTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(10, 36)]
    [InlineData(-10, -36)]
    [InlineData(100.0 / 3.6, 100)]
    public void ConvertsMetresPerSecondToKilometresPerHour(double metresPerSecond, double expected) =>
        Assert.Equal(expected, SpeedConversion.ToKilometresPerHour(metresPerSecond), precision: 9);

    [Fact]
    public void ConvertingBackAndForthKeepsTheValue() =>
        Assert.Equal(
            160,
            SpeedConversion.ToKilometresPerHour(SpeedConversion.ToMetresPerSecond(160)),
            precision: 9);
}
