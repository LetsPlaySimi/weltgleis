using Weltgleis.Core.Network;
using Weltgleis.Core.Terrain;

namespace Weltgleis.Core.Looks;

/// <summary>A species that grows in a country, with how common it is among its kind.</summary>
/// <param name="Species">The name that the game has models for, for example "birch".</param>
public sealed record TreeStyle(string Species, PlantKind Kind, double Weight);

/// <summary>Decides of which species a tree is and which model of it stands there.</summary>
public static class Stand
{
    /// <summary>Metres within which two trees of the same species shall not have the same shape.</summary>
    public const double Apart = 12;
    private const double Patch = 90; // m, the size of the places where one species is more common (estimate)
    private const int SpeciesPurpose = 70, PatchPurpose = 700, VariantPurpose = 41;

    /// <param name="plants">All plants of an area, with those up to <see cref="Apart"/> beyond its edges.</param>
    /// <param name="variants">How many shapes there are of a species.</param>
    /// <returns>For each plant the index in the styles and that of the shape. The species is -1 if none fits.</returns>
    public static (int Species, int Variant)[] Choose(IReadOnlyList<Plant> plants, GeoFrame frame, IReadOnlyList<TreeStyle> styles, Func<string, int> variants)
    {
        var things = new Variation[plants.Count];
        var result = new (int Species, int Variant)[plants.Count];
        var weights = new double[styles.Count];
        for (var i = 0; i < plants.Count; i++)
        {
            var (latitude, longitude) = frame.ToGeo(new(plants[i].X, plants[i].Z));
            things[i] = Variation.At(latitude, longitude);
            var (any, last) = (0, -1);
            for (var s = 0; s < styles.Count; s++)
            {
                weights[s] = styles[s].Kind == plants[i].Kind ? styles[s].Weight : 0;
                if (weights[s] > 0) (any, last) = (any + 1, s);
            }
            if (any > 1)
                for (var s = 0; s < styles.Count; s++)
                    if (weights[s] > 0) weights[s] *= Math.Exp(3 * (Variation.Field(latitude, longitude, Patch, PatchPurpose + s) - 0.5));
            result[i] = (any > 1 ? things[i].Pick(SpeciesPurpose, weights) : last, 0);
        }

        foreach (var species in Enumerable.Range(0, plants.Count).Where(i => result[i].Species >= 0).GroupBy(i => result[i].Species))
        {
            var members = species.ToArray();
            (int, int) Cell(int member) => ((int)Math.Floor(plants[members[member]].X / Apart), (int)Math.Floor(plants[members[member]].Z / Apart));
            var cells = Enumerable.Range(0, members.Length).ToLookup(Cell);
            IEnumerable<int> Near(int member)
            {
                var (x, z) = Cell(member);
                var here = plants[members[member]];
                for (var dx = -1; dx <= 1; dx++)
                    for (var dz = -1; dz <= 1; dz++)
                        foreach (var other in cells[(x + dx, z + dz)])
                            if (new Point(plants[members[other]].X - here.X, plants[members[other]].Z - here.Z).Length < Apart) yield return other;
            }
            var shapes = Variation.PickApart([.. members.Select(m => things[m])], VariantPurpose, variants(styles[species.Key].Species), Near);
            for (var k = 0; k < members.Length; k++) result[members[k]].Variant = shapes[k];
        }
        return result;
    }
}
