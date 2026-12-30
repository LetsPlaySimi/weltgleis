using Weltgleis.Core.Looks;
using Weltgleis.Core.Network;
using Weltgleis.Core.Terrain;
using Weltgleis.Geo;

namespace Weltgleis.Core.Tests.Looks;

public class StandTests
{
    // Mönchengladbach and Rheydt, as the origins of two routes.
    private static readonly GeoFrame Frame = new(51.17808, 6.44456), Other = new(51.1632, 6.4397);

    private static readonly TreeStyle[] Styles =
        [new("birch", PlantKind.Broadleaf, 1), new("oak", PlantKind.Broadleaf, 3), new("spruce", PlantKind.Conifer, 1)];

    /// <summary>A track far away from everything, so that only the wood is left.</summary>
    private static Planting Wood(GeoFrame frame, Point middle)
    {
        const int half = 40; // cells of 10 m
        var cover = Enumerable.Repeat(LandCover.MixedForest, 4 * half * half).ToArray();
        var scenery = new Scenery(middle.X - 10 * half, middle.Z - 10 * half, 10, 2 * half, 2 * half, cover, [], []);
        var graph = new TrackGraph(new NetworkData
        {
            Format = 1,
            Name = "Test",
            Attribution = "none",
            OriginLatitude = frame.Latitude,
            OriginLongitude = frame.Longitude,
            From = "A",
            To = "B",
            Nodes = [new(1, middle.X - 5000, middle.Z), new(2, middle.X - 4500, middle.Z)],
            Ways = [new WayData { Id = 1, Nodes = [1, 2] }],
            Stations = [],
        });
        return new Planting(scenery, graph);
    }

    [Fact]
    public void The_frame_agrees_with_the_projection()
    {
        var at = new Point(1234.5, -678.9);
        var (latitude, longitude) = Frame.ToGeo(at);
        var geo = Projection.ToGeo(Frame.Latitude, Frame.Longitude, at);
        Assert.Equal((geo.Latitude, geo.Longitude), (latitude, longitude));
        var (east, north) = Frame.Surface(at);
        var back = Frame.FromSurface(east, north);
        Assert.Equal(0, (back - at).Length, 6);
    }

    [Fact]
    public void The_same_trees_stand_in_a_wood_on_two_routes()
    {
        var middle = new Point(700, 900);
        var (latitude, longitude) = Frame.ToGeo(middle);
        var there = Projection.ToLocal(Other.Latitude, Other.Longitude, new GeoPoint(latitude, longitude));
        Assert.True((there - middle).Length > 1000);

        const double size = 300, margin = Stand.Apart;
        List<(double East, double North, int Species, int Variant, double Height)> Trees(GeoFrame frame, Point at)
        {
            var plants = Wood(frame, at).Plants(at.X - size / 2 - margin, at.Z - size / 2 - margin, size + 2 * margin).ToList();
            return plants.Zip(Stand.Choose(plants, frame, Styles, _ => 5), (p, c) => (Plant: p, Choice: c))
                // Away from the edge, because the two squares are not exactly the same.
                .Where(t => Math.Abs(t.Plant.X - at.X) < size / 2 - 1 && Math.Abs(t.Plant.Z - at.Z) < size / 2 - 1)
                .Select(t => (Surface: frame.Surface(new(t.Plant.X, t.Plant.Z)), t.Plant, t.Choice))
                .Select(t => (t.Surface.East, t.Surface.North, t.Choice.Species, t.Choice.Variant, t.Plant.Height))
                .OrderBy(t => t.East).ToList();
        }
        var (one, two) = (Trees(Frame, middle), Trees(Other, there));
        Assert.InRange(one.Count, 800, 2500);
        Assert.InRange(Math.Abs(one.Count - two.Count), 0, 5);
        var same = one.Count(a => two.Any(b => Math.Abs(a.East - b.East) < 0.01 && Math.Abs(a.North - b.North) < 0.01
            && a.Species == b.Species && a.Variant == b.Variant && Math.Abs(a.Height - b.Height) < 0.01));
        Assert.InRange(same / (double)one.Count, 0.99, 1);
    }

    [Fact]
    public void Trees_are_of_a_species_that_fits_and_neighbours_differ()
    {
        var plants = Wood(Frame, new(0, 0)).Plants(-200, -200, 400).ToList();
        var chosen = Stand.Choose(plants, Frame, Styles, _ => 5);
        for (var i = 0; i < plants.Count; i++)
        {
            Assert.InRange(chosen[i].Variant, 0, 4);
            if (plants[i].Kind == PlantKind.Bush) Assert.Equal(-1, chosen[i].Species); // no style has bushes here
            else Assert.Equal(plants[i].Kind, Styles[chosen[i].Species].Kind);
        }
        var broadleaf = chosen.Where((_, i) => plants[i].Kind == PlantKind.Broadleaf).ToList();
        Assert.InRange(broadleaf.Count(c => c.Species == 0) / (double)broadleaf.Count, 0.12, 0.42);

        var (pairs, equal) = (0, 0);
        for (var i = 0; i < plants.Count; i++)
            for (var k = i + 1; k < plants.Count; k++)
            {
                if (new Point(plants[i].X - plants[k].X, plants[i].Z - plants[k].Z).Length > 7 || chosen[i].Species != chosen[k].Species) continue;
                pairs++;
                if (chosen[i].Variant == chosen[k].Variant) equal++;
            }
        // By chance it would be one in five.
        Assert.InRange(equal / (double)pairs, 0, 0.12);
    }

    [Fact]
    public void Ranks_thin_a_wood_out_evenly()
    {
        var plants = Wood(Frame, new(0, 0)).Plants(-200, -200, 400).ToList();
        Assert.InRange(plants.Count(p => p.Rank < 0.5) / (double)plants.Count, 0.45, 0.55);
    }
}
