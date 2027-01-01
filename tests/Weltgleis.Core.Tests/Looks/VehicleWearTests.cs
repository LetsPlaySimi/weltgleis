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

    [Fact]
    public void AWashedVehicleCanBeOld()
    {
        var random = new Random(7);
        for (var i = 0; i < 100; i++)
        {
            var wear = VehicleWear.Throw(new(0, 0.1), random, new(0.7, 0.9));
            Assert.InRange(wear.Age, 0.7, 0.9);
            Assert.True(wear.Sides <= 0.1);
            Assert.InRange(VehicleWear.Throw(new(0.2, 0.3), random).Age, 0.2, 0.3);
        }
    }

    [Fact]
    public void OnlyOldSheetsAreUneven()
    {
        Assert.Equal(default, SheetMetal.Of(BodyShell.Steel, 0.4));
        var (young, old) = (SheetMetal.Of(BodyShell.Steel, 0.55), SheetMetal.Of(BodyShell.Steel, 1));
        Assert.True(young.Dents > 0 && young.Dents < old.Dents);
        Assert.InRange(old.Dents, 0.001, 0.006);
        Assert.True(SheetMetal.Of(BodyShell.Aluminium, 1).Fields < SheetMetal.Of(BodyShell.Ribbed, 1).Fields);
    }

    [Theory]
    [InlineData(0, 1, true)]
    [InlineData(0.5, 0.5, true)]
    [InlineData(0.6, 0.5, false)]
    [InlineData(-0.1, 0.5, false)]
    [InlineData(0, 1.1, false)]
    public void RangesLieBetweenNewAndNeglected(double from, double to, bool possible) => Assert.Equal(possible, new WearRange(from, to).IsPossible);
}
