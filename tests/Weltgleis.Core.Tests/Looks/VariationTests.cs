using Weltgleis.Core.Looks;
using Weltgleis.Core.Network;
using Weltgleis.Geo;

namespace Weltgleis.Core.Tests.Looks;

public class VariationTests
{
    // Mönchengladbach and Rheydt, as the origins of two routes.
    private static readonly GeoPoint Origin = new(51.17808, 6.44456), OtherOrigin = new(51.1632, 6.4397);

    private static IEnumerable<GeoPoint> Places(int count)
    {
        for (var i = 0; i < count; i++)
            yield return Projection.ToGeo(Origin.Latitude, Origin.Longitude, new Point(i % 100 * 17.3 - 800, i / 100 * 23.7 - 900));
    }

    private static Variation At(GeoPoint place) => Variation.At(place.Latitude, place.Longitude);

    /// <summary>The place as a route with this origin stores it, rounded to a centimetre.</summary>
    private static GeoPoint Stored(GeoPoint origin, GeoPoint place)
    {
        var local = Projection.ToLocal(origin.Latitude, origin.Longitude, place);
        return Projection.ToGeo(origin.Latitude, origin.Longitude, new Point(Math.Round(local.X, 2), Math.Round(local.Z, 2)));
    }

    [Fact]
    public void The_same_place_has_the_same_value_on_routes_with_different_origins()
    {
        foreach (var place in Places(1000))
        {
            var (here, there) = (Projection.ToLocal(Origin.Latitude, Origin.Longitude, place), Projection.ToLocal(OtherOrigin.Latitude, OtherOrigin.Longitude, place));
            Assert.True((here - there).Length > 1000);
            Assert.Equal(At(Projection.ToGeo(Origin.Latitude, Origin.Longitude, here)).Value(1),
                At(Projection.ToGeo(OtherOrigin.Latitude, OtherOrigin.Longitude, there)).Value(1), 6);
        }
    }

    [Fact]
    public void Rounding_to_a_centimetre_hardly_changes_anything()
    {
        var places = Places(5000).ToList();
        var (biggest, other) = (0.0, 0);
        foreach (var place in places)
        {
            var (a, b) = (At(Stored(Origin, place)), At(Stored(OtherOrigin, place)));
            biggest = Math.Max(biggest, Math.Abs(a.Value(1) - b.Value(1)));
            if (a.Pick(2, 5) != b.Pick(2, 5)) other++;
        }
        Assert.InRange(biggest, 0, 0.03);
        // A choice between things has to change somewhere. In a grid of cells of the same size it would be about one in a hundred.
        Assert.InRange(other / (double)places.Count, 0, 0.01);
    }

    [Fact]
    public void All_values_are_equally_likely()
    {
        var values = Places(20000).Select(p => At(p).Value(3)).ToList();
        for (var i = 0; i < 10; i++) Assert.InRange(values.Count(v => v >= i / 10.0 && v < (i + 1) / 10.0) / 20000.0, 0.08, 0.12);
        var names = Enumerable.Range(0, 20000).Select(i => Variation.Of(i).Value(3)).ToList();
        for (var i = 0; i < 10; i++) Assert.InRange(names.Count(v => v >= i / 10.0 && v < (i + 1) / 10.0) / 20000.0, 0.09, 0.11);
    }

    [Fact]
    public void Things_are_picked_as_often_as_their_weight_says()
    {
        var picks = Enumerable.Range(0, 20000).Select(i => Variation.Of(i).Pick(1, 1, 3, 0, 6)).ToList();
        Assert.InRange(picks.Count(p => p == 0) / 20000.0, 0.09, 0.11);
        Assert.InRange(picks.Count(p => p == 1) / 20000.0, 0.28, 0.32);
        Assert.DoesNotContain(2, picks);
        Assert.InRange(picks.Count(p => p == 3) / 20000.0, 0.58, 0.62);
    }

    [Fact]
    public void Neighbours_differ()
    {
        // A row of trees seven metres apart.
        var things = Enumerable.Range(0, 2000).Select(i => At(Projection.ToGeo(Origin.Latitude, Origin.Longitude, new Point(i * 7, 0)))).ToList();
        IEnumerable<int> Near(int i) => new[] { i - 1, i + 1 }.Where(n => n >= 0 && n < things.Count);
        var kinds = Variation.PickApart(things, 5, 5, Near);
        Assert.InRange(Enumerable.Range(1, things.Count - 1).Count(i => kinds[i] == kinds[i - 1]) / 2000.0, 0, 0.03);
        for (var kind = 0; kind < 5; kind++) Assert.InRange(kinds.Count(k => k == kind) / 2000.0, 0.15, 0.25);
    }

    [Fact]
    public void Names_and_numbers_give_the_same_answer_on_every_computer()
    {
        Assert.Equal(0.7413, Variation.Of("Rheydt Hauptbahnhof").Value(1), 4);
        Assert.Equal(0.7200, Variation.Of(36132033).Value(1), 4);
        Assert.Equal(0.0707, Variation.At(51.1632, 6.4397).Value(1), 4);
    }

    [Fact]
    public void Patterns_on_the_ground_lie_in_the_same_place_on_every_route()
    {
        foreach (var place in Places(500))
        {
            var here = SurfaceGrid.At(place.Latitude, place.Longitude);
            var there = Projection.ToGeo(OtherOrigin.Latitude, OtherOrigin.Longitude, Projection.ToLocal(OtherOrigin.Latitude, OtherOrigin.Longitude, place));
            var (east, north) = SurfaceGrid.At(there.Latitude, there.Longitude);
            Assert.Equal(here.East, east, 5);
            Assert.Equal(here.North, north, 5);
        }
        // One metre in the scene is one metre of pattern, also 100 km from the origin.
        var (a, b) = (Projection.ToGeo(Origin.Latitude, Origin.Longitude, new Point(100_000, 0)), Projection.ToGeo(Origin.Latitude, Origin.Longitude, new Point(100_001, 0)));
        Assert.Equal(1, SurfaceGrid.At(b.Latitude, b.Longitude).East - SurfaceGrid.At(a.Latitude, a.Longitude).East, 0.02);
    }

    [Fact]
    public void Most_things_are_normally_worn_and_few_are_filthy()
    {
        var dirt = Enumerable.Range(0, 10000).Select(i => Condition.Of(Variation.Of(i), new(0.4, 0.3)).Dirt).ToList();
        Assert.InRange(dirt.Count(d => d is > 0.25 and < 0.6) / 10000.0, 0.85, 1);
        Assert.InRange(dirt.Count(d => d > 0.8) / 10000.0, 0.005, 0.05);
    }

    [Fact]
    public void Stations_have_different_characters()
    {
        var stations = Enumerable.Range(0, 3000).Select(i => StationCharacter.Of(Variation.Of($"Station {i}"), [3, 2, 1])).ToList();
        Assert.InRange(stations.Count(s => s.Upkeep == Upkeep.Normal) / 3000.0, 0.5, 0.6);
        Assert.InRange(stations.Count(s => s.Upkeep == Upkeep.RunDown) / 3000.0, 0.16, 0.24);
        Assert.InRange(stations.Count(s => s.Paving == 0) / 3000.0, 0.45, 0.55);
        Assert.Equal(StationCharacter.Of(Variation.Of("Rheydt"), [3, 2, 1]), StationCharacter.Of(Variation.Of("Rheydt"), [3, 2, 1]));
    }
}
