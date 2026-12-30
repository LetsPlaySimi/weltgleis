using Weltgleis.Core.Looks;

namespace Weltgleis.Core.Tests.Looks;

public sealed class VehicleWearTests
{
    private static double[] Parts(VehicleWear w) => [w.Sides, w.Frame, w.Roof, w.Ends, w.Glass, w.Scratches, w.Floor, w.Buffers];

    private static List<VehicleWear> Many(WearRange range)
    {
        var random = new Random(7);
        return Enumerable.Range(0, 500).Select(_ => VehicleWear.Throw(range, random)).ToList();
    }

    [Fact]
    public void EveryPartStaysInTheRange()
    {
        Assert.All(Many(new(0.3, 0.7)).SelectMany(Parts), part => Assert.InRange(part, 0.3, 0.7));
        Assert.All(Many(new(0, 0)).SelectMany(Parts), part => Assert.Equal(0, part));
    }

    [Fact]
    public void TheWholeRangeOccursAndNoTwoVehiclesAreTheSame()
    {
        var many = Many(new(0, 1));
        Assert.True(many.Min(w => Parts(w).Average()) < 0.05);
        Assert.True(many.Max(w => Parts(w).Average()) > 0.85);
        Assert.Equal(many.Count, many.Distinct().Count());
        Assert.Equal(many.Count, many.Select(w => w.Seed).Distinct().Count());
    }

    [Fact]
    public void ThePartsOfAVehicleDifferButBelongTogether()
    {
        foreach (var wear in Many(new(0.2, 0.9)))
        {
            var parts = Parts(wear);
            Assert.True(parts.Max() > parts.Min());
            Assert.True(parts.Max() - parts.Min() < 0.75);
        }
    }

    [Theory]
    [InlineData(0, 1, true)]
    [InlineData(0.5, 0.5, true)]
    [InlineData(0.6, 0.5, false)]
    [InlineData(-0.1, 0.5, false)]
    [InlineData(0, 1.1, false)]
    public void RangesLieBetweenNewAndNeglected(double from, double to, bool possible) => Assert.Equal(possible, new WearRange(from, to).IsPossible);
}
