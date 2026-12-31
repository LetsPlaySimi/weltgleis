using System.Numerics;
using Weltgleis.Core.Looks;

namespace Weltgleis.Core.Tests.Looks;

public sealed class VehicleFormTests
{
    /// <summary>A rectangle of two faces.</summary>
    private static IEnumerable<VehicleForm.Face> Plate(Vector3 corner, Vector3 along, Vector3 across, Vector3 normal)
    {
        yield return new(corner, corner + along, corner + along + across, normal);
        yield return new(corner, corner + along + across, corner + across, normal);
    }

    private static IEnumerable<VehicleForm.Face> Coach()
    {
        const float half = 1.4f, low = 1.2f, top = 3.6f, length = 26;
        foreach (var side in new[] { -1f, 1f })
        {
            foreach (var face in Plate(new(side * half, low, -length / 2), new(0, 0, length), new(0, top - low, 0), new(side, 0, 0))) yield return face;
            // A box under the frame is no wall either.
            foreach (var face in Plate(new(side * 1.3f, 0.4f, -4), new(0, 0, 8), new(0, 0.7f, 0), new(side, 0, 0))) yield return face;
            // The lining inside looks towards the middle and is no wall.
            foreach (var face in Plate(new(side * (half - 0.1f), low, -length / 2), new(0, 0, length), new(0, 1, 0), new(-side, 0, 0))) yield return face;
        }
        foreach (var face in Plate(new(-1.3f, 1.25f, -12), new(0, 0, 24), new(2.6f, 0, 0), Vector3.UnitY)) yield return face;
        foreach (var face in Plate(new(-1.3f, 1.95f, -2), new(0, 0, 4), new(1, 0, 0), Vector3.UnitY)) yield return face; // tables
        foreach (var face in Plate(new(-1.3f, 4, -13), new(0, 0, 26), new(2.6f, 0, 0), Vector3.UnitY)) yield return face; // the roof
    }

    [Fact]
    public void WallsAndFloorAreFoundInTheModel()
    {
        var form = VehicleForm.Of(Coach());
        Assert.InRange(form.SideLow, 1.2, 1.45);
        Assert.InRange(form.SideTop, 3.4, 3.6);
        Assert.Equal(1.4, form.HalfWidth, 3);
        Assert.Equal(1.25, form.Floor, 1);
        Assert.Null(form.Contact);
    }

    [Fact]
    public void ARaisedPantographIsFoundAndALoweredOneIsNot()
    {
        // One lies on the roof at the front, the other touches the wire 6 m behind the middle.
        var form = VehicleForm.Of([.. Coach(), .. Plate(new(-0.8f, 4.4f, -7), new(0, 0, 0.3f), new(1.6f, 0, 0), Vector3.UnitY), .. Plate(new(-0.8f, 5.48f, 5.9f), new(0, 0, 0.2f), new(1.6f, 0, 0), Vector3.UnitY)]);
        Assert.NotNull(form.Contact);
        Assert.Equal(6, form.Contact.Value, 1);
    }

    [Fact]
    public void AModelWithoutWallsGetsUsualHeights()
    {
        Assert.Equal(VehicleForm.Usual, VehicleForm.Of([]));
        Assert.Equal(VehicleForm.Usual, VehicleForm.Of(Plate(new(-1, 1.2f, -5), new(0, 0, 10), new(2, 0, 0), Vector3.UnitY)));
    }
}
