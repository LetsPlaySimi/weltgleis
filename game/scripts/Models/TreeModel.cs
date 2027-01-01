using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace Weltgleis.Game.Models;

/// <summary>
/// Grows trees: a trunk, branches that leave it and twigs with leaves on cards. Every variant of a species has another trunk,
/// another crown and another way to grow, and all levels of detail come from the same tree, so that they have the same shape.
/// </summary>
internal static class TreeModel
{
    /// <summary>How one variant grows. Lengths are metres, angles radians from the direction of the trunk.</summary>
    /// <param name="Trunks">Birches often have two or three trunks from one root, bushes many.</param>
    /// <param name="CrownFrom">Where the branches begin, as a share of the height.</param>
    /// <param name="Fullness">Where in the crown the branches are longest: 0 at the bottom, 1 at the top.</param>
    /// <param name="Droop">How much the ends of the branches hang down.</param>
    private sealed record Habit(int Seed, float Height, float Radius, int Trunks, float Lean, float Wiggle, float CrownFrom, float CrownWidth, float Fullness,
        int Branches, float Angle, float Droop, float Gaps);

    /// <summary>What all variants of a species have in common.</summary>
    /// <param name="Cone">Whether the crown is pointed instead of round.</param>
    /// <param name="High">The colour of the trunk further up.</param>
    /// <param name="Hang">How much twigs hang even where the branches do not. Below zero they stand up.</param>
    /// <param name="Density">Twigs for each metre of a branch.</param>
    /// <param name="Twig">Length of a twig in metres.</param>
    /// <param name="Through">How much light comes through the leaves.</param>
    /// <param name="Bands">Metres up to which each of the three levels is seen, before the tree becomes a picture.</param>
    private sealed record Species(string Name, bool Cone, Mat Bark, Color Low, Color High, Color Branch, float Hang, float Density, float Twig, float Through, float[] Bands, float Seen, Habit[] Habits);

    private static readonly float[] TreeBands = [38, 105, 230], BushBands = [18, 48, 110];

    // Shapes and sizes from photos of trees that stand alone, see docs/models.md.
    private static readonly Species[] All =
    [
        new("birch", false, Mat.BirchBark, Colors.White, Colors.White, new(0.62f, 0.52f, 0.46f), 0.45f, 6.5f, 0.9f, 0.5f, TreeBands, 2500,
        [
            // Slender, as in a row beside the line.
            new(101, 17.5f, 0.15f, 1, 0.03f, 0.25f, 0.24f, 2.7f, 0.35f, 46, 0.75f, 0.9f, 0),
            // Old and broad, with long hanging twigs.
            new(202, 19.5f, 0.24f, 1, 0.05f, 0.5f, 0.2f, 4.3f, 0.45f, 58, 0.95f, 1.35f, 0.1f),
            // Two trunks that lean away from each other.
            new(303, 15.5f, 0.14f, 2, 0.17f, 0.35f, 0.22f, 2.7f, 0.4f, 36, 0.8f, 1.05f, 0),
            // Young and pointed.
            new(404, 9.5f, 0.075f, 1, 0.02f, 0.15f, 0.12f, 1.75f, 0.2f, 38, 0.6f, 0.5f, 0),
            // Bent by the wind, with a crown on one side.
            new(505, 14.5f, 0.17f, 1, 0.14f, 0.8f, 0.34f, 3.5f, 0.55f, 42, 1.0f, 1.2f, 0.3f),
            // Three thin trunks on a bank.
            new(606, 12.5f, 0.095f, 3, 0.22f, 0.4f, 0.2f, 2.0f, 0.4f, 25, 0.7f, 0.9f, 0),
        ]),
        new("oak", false, Mat.RoughBark, new(0.62f, 0.58f, 0.52f), new(0.62f, 0.58f, 0.52f), new(0.6f, 0.56f, 0.5f), 0.05f, 6.6f, 0.86f, 0.4f, TreeBands, 2500,
        [
            // Broad and round.
            new(1101, 17, 0.42f, 1, 0.03f, 0.6f, 0.2f, 5.6f, 0.45f, 40, 1.15f, 0.35f, 0),
            // Taller, as in a wood.
            new(1202, 21, 0.38f, 1, 0.03f, 0.5f, 0.32f, 4.9f, 0.5f, 42, 1.0f, 0.3f, 0),
            // Old, with gaps where branches have broken off.
            new(1303, 16, 0.5f, 1, 0.07f, 1.0f, 0.22f, 5.5f, 0.55f, 34, 1.25f, 0.45f, 0.4f),
            // Forked low above the ground.
            new(1404, 15.5f, 0.3f, 2, 0.24f, 0.6f, 0.24f, 3.9f, 0.5f, 24, 1.0f, 0.3f, 0),
            // Young.
            new(1505, 10, 0.14f, 1, 0.03f, 0.35f, 0.18f, 3.1f, 0.4f, 34, 0.9f, 0.2f, 0),
        ]),
        new("maple", false, Mat.RoughBark, new(0.64f, 0.61f, 0.56f), new(0.64f, 0.61f, 0.56f), new(0.62f, 0.57f, 0.5f), 0.3f, 6.6f, 0.82f, 0.45f, TreeBands, 2500,
        [
            // A dense egg, as sycamores grow in the open.
            new(2101, 18, 0.32f, 1, 0.02f, 0.3f, 0.17f, 4.9f, 0.38f, 46, 0.85f, 0.3f, 0),
            // Slender.
            new(2202, 20, 0.27f, 1, 0.03f, 0.35f, 0.26f, 3.9f, 0.42f, 48, 0.75f, 0.25f, 0),
            // Two trunks.
            new(2303, 15, 0.22f, 2, 0.18f, 0.4f, 0.2f, 3.4f, 0.4f, 28, 0.8f, 0.3f, 0),
            // Self-sown beside the line.
            new(2404, 8.5f, 0.09f, 1, 0.04f, 0.25f, 0.12f, 2.3f, 0.35f, 34, 0.75f, 0.2f, 0.1f),
        ]),
        new("spruce", true, Mat.RoughBark, new(0.68f, 0.56f, 0.48f), new(0.66f, 0.53f, 0.44f), new(0.5f, 0.42f, 0.35f), 0.75f, 6.2f, 0.8f, 0.12f, TreeBands, 2500,
        [
            // Branches down to the ground, as at the edge of a wood.
            new(3101, 21, 0.23f, 1, 0.01f, 0.08f, 0.05f, 3.3f, 0, 96, 1.4f, 0.35f, 0),
            // Taller and narrow.
            new(3202, 25, 0.24f, 1, 0.01f, 0.08f, 0.14f, 2.7f, 0, 100, 1.45f, 0.45f, 0),
            // From inside a plantation: the lower half is bare.
            new(3303, 23, 0.2f, 1, 0.02f, 0.12f, 0.42f, 2.6f, 0, 66, 1.35f, 0.4f, 0.1f),
            // Young.
            new(3404, 9, 0.09f, 1, 0.01f, 0.05f, 0.03f, 2.0f, 0, 66, 1.3f, 0.15f, 0),
            // Thin after dry years.
            new(3505, 20, 0.19f, 1, 0.03f, 0.15f, 0.2f, 2.9f, 0, 62, 1.45f, 0.5f, 0.35f),
        ]),
        new("pine", false, Mat.RoughBark, new(0.64f, 0.54f, 0.48f), new(0.92f, 0.58f, 0.36f), new(0.78f, 0.52f, 0.36f), -0.4f, 15, 0.7f, 0.12f, TreeBands, 2500,
        [
            // The bare trunk of a plantation with a small crown.
            new(4101, 20, 0.19f, 1, 0.03f, 0.35f, 0.62f, 2.7f, 0.55f, 26, 1.05f, 0.1f, 0),
            // A broader crown in the open.
            new(4202, 16, 0.24f, 1, 0.06f, 0.7f, 0.4f, 3.9f, 0.6f, 30, 1.15f, 0.15f, 0.15f),
            // Crooked, with the crown in storeys.
            new(4303, 14, 0.2f, 1, 0.12f, 1.1f, 0.45f, 3.3f, 0.5f, 20, 1.3f, 0.2f, 0.35f),
            // Young.
            new(4404, 8, 0.1f, 1, 0.02f, 0.15f, 0.14f, 2.0f, 0.25f, 32, 0.95f, 0, 0),
        ]),
        new("hazel", false, Mat.RoughBark, new(0.62f, 0.55f, 0.47f), new(0.6f, 0.53f, 0.45f), new(0.56f, 0.48f, 0.4f), 0.15f, 7, 0.75f, 0.45f, BushBands, 900,
        [
            new(5101, 4.5f, 0.032f, 7, 0.38f, 0.3f, 0.1f, 0.95f, 0.5f, 9, 0.8f, 0.4f, 0),
            // Lower and wider.
            new(5202, 3.2f, 0.028f, 8, 0.62f, 0.3f, 0.06f, 0.85f, 0.5f, 8, 0.85f, 0.4f, 0),
            // High and narrow.
            new(5303, 5.6f, 0.036f, 5, 0.24f, 0.35f, 0.14f, 1.0f, 0.45f, 12, 0.75f, 0.45f, 0),
            // With gaps.
            new(5404, 3.9f, 0.03f, 6, 0.5f, 0.45f, 0.1f, 0.95f, 0.5f, 8, 0.9f, 0.5f, 0.3f),
        ]),
    ];

    /// <summary>All variants of all species, in the order of the rows of the picture for afar.</summary>
    private static readonly (Species Species, Habit Habit)[] Rows = [.. All.SelectMany(s => s.Habits.Select(h => (s, h)))];

    /// <summary>How many variants there are of a species, or 0 if it is unknown.</summary>
    public static int Variants(string species) => All.FirstOrDefault(s => s.Name == species)?.Habits.Length ?? 0;

    private static int RowOf(string species, int variant) => Array.FindIndex(Rows, r => r.Species.Name == species) + variant;

    public static LodKind KindOf(string species, int variant) => Kinds[RowOf(species, variant)];

    /// <summary>Metres that the model is high.</summary>
    public static float HeightOf(string species, int variant) => Rows[RowOf(species, variant)].Habit.Height;

    /// <summary>What the shaders need to know of a tree. In the place of the dirt is the row of its picture.</summary>
    public static Vector4 ToLook(string species, int variant, float seed, float shade) => new(seed, (RowOf(species, variant) + 0.5f) / 64, 0.3f, shade);

    private sealed record Limb(Vector3[] Points, float Radius, float EndRadius, int Order);

    private sealed record Card(Vector3 Root, Vector3 Down, Vector3 Side, float Length, int Twig, float Light, float Warm, Vector3 Out, float Rank);

    private sealed record Tree(List<Limb> Limbs, List<Card> Cards);

    private static Tree Grow(Species species, Habit h)
    {
        var random = new Random(h.Seed);
        float Next(float low, float high) => low + (float)random.NextDouble() * (high - low);
        var (limbs, cards) = (new List<Limb>(), new List<Card>());
        var middle = new Vector3(0, h.Height * (h.CrownFrom + 1) / 2, 0);
        var half = new Vector3(h.CrownWidth, h.Height * (1 - h.CrownFrom) / 2, h.CrownWidth);
        var bare = Next(0, Mathf.Tau); // the side with fewer branches

        for (var trunk = 0; trunk < h.Trunks; trunk++)
        {
            var towards = Vector3.Forward.Rotated(Vector3.Up, Mathf.Tau * trunk / h.Trunks + Next(-0.4f, 0.4f));
            var height = h.Height * (trunk == 0 ? 1 : Next(0.78f, 0.95f));
            const int parts = 14;
            var points = new Vector3[parts + 1];
            var (swing, phase) = (Next(0.6f, 1.2f) * h.Wiggle, Next(0, 6.3f));
            var across = towards.Cross(Vector3.Up);
            for (var i = 0; i <= parts; i++)
            {
                var t = (float)i / parts;
                // Leaning at the root and more upright above.
                var out_ = h.Lean * height * (t - 0.35f * t * t) + (h.Trunks > 1 ? 0.12f : 0);
                points[i] = towards * (out_ + 0.35f * swing * (Mathf.Sin(t * 5 + phase) - Mathf.Sin(phase)) * t)
                    + across * 0.4f * swing * Mathf.Sin(t * 6.5f + phase * 2) * t + new Vector3(0, -0.3f + t * (height + 0.3f), 0);
            }
            var radius = h.Radius * (trunk == 0 ? 1 : Next(0.75f, 0.95f));
            limbs.Add(new(points, radius, 0.012f, 0));

            Vector3 On(float t)
            {
                var f = Mathf.Clamp(t, 0, 1) * parts;
                var i = Math.Min((int)f, parts - 1);
                return points[i].Lerp(points[i + 1], f - i);
            }

            var turn = Next(0, 6.3f);
            for (var b = 0; b < h.Branches; b++)
            {
                var up = (b + Next(0, 0.8f)) / h.Branches;
                var t = Mathf.Lerp(h.CrownFrom, 0.985f, Mathf.Pow(up, 0.9f));
                turn += 2.4f + Next(-0.35f, 0.35f);
                var direction = new Vector3(Mathf.Cos(turn), 0, Mathf.Sin(turn));
                if (Mathf.Cos(turn - bare) > 0.3f && random.NextDouble() < h.Gaps) continue;
                if (h.Trunks > 1 && direction.Dot(towards) < -0.5f && random.NextDouble() < 0.6) continue;
                // The outline of the crown: narrow at both ends, widest where the habit says.
                var wide = species.Cone ? 0.96f * (1 - up) : up < h.Fullness ? Mathf.Lerp(0.55f, 1, up / Math.Max(h.Fullness, 0.01f)) : Mathf.Sqrt(Math.Max(0, 1 - Mathf.Pow((up - h.Fullness) / (1 - h.Fullness), 2)));
                var length = h.CrownWidth * ((species.Cone ? 0.08f : 0.16f) + 0.9f * wide) * Next(0.72f, 1.12f);
                var angle = h.Angle * Mathf.Lerp(1.15f, 0.55f, up);
                AddBranch(On(t), direction, length, angle, radius * (1 - t) * 0.42f + 0.012f, 1, species, h, random, limbs, cards, middle, half);
            }
        }
        return new(limbs, cards);
    }

    private static void AddBranch(Vector3 from, Vector3 direction, float length, float angle, float radius, int order, Species species, Habit h, Random random,
        List<Limb> limbs, List<Card> cards, Vector3 middle, Vector3 half)
    {
        float Next(float low, float high) => low + (float)random.NextDouble() * (high - low);
        const int parts = 6;
        var points = new Vector3[parts + 1];
        points[0] = from;
        var heading = (direction * Mathf.Sin(angle) + Vector3.Up * Mathf.Cos(angle)).Normalized();
        for (var i = 1; i <= parts; i++)
        {
            points[i] = points[i - 1] + heading * (length / parts);
            // Up at first, then the weight of the twigs pulls the end down.
            var pull = h.Droop * Mathf.Pow((float)i / parts, 1.6f) * 0.42f;
            heading = (heading + Vector3.Down * pull + new Vector3(Next(-0.16f, 0.16f), Next(-0.1f, 0.1f), Next(-0.16f, 0.16f))).Normalized();
        }
        limbs.Add(new(points, radius, 0.005f, order));
        Vector3 On(float t)
        {
            var f = Mathf.Clamp(t, 0, 1) * parts;
            var i = Math.Min((int)f, parts - 1);
            return points[i].Lerp(points[i + 1], f - i);
        }

        if (order == 1)
        {
            var count = Math.Max(2, (int)(length * 1.9f));
            for (var i = 0; i < count; i++)
            {
                var t = Mathf.Lerp(0.3f, 0.95f, (i + Next(0, 0.9f)) / count);
                var side = (i % 2 == 0 ? 1 : -1) * Next(0.5f, 1.1f);
                AddBranch(On(t), direction.Rotated(Vector3.Up, side), length * Next(0.28f, 0.5f) * (1.15f - 0.5f * t), angle + Next(-0.1f, 0.5f), radius * 0.45f, 2, species, h, random, limbs, cards, middle, half);
            }
        }

        // Twigs hang from the outer part of every branch.
        var twigs = Math.Max(2, (int)(length * species.Density * (order == 1 ? 1 : 1.23f)));
        for (var i = 0; i < twigs; i++)
        {
            var t = Mathf.Lerp(order == 1 ? 0.35f : 0.1f, 1, (i + Next(0, 0.95f)) / twigs);
            var root = On(t);
            var out_ = ((root - middle) / half).LimitLength(1.4f);
            var hang = (Vector3.Down * (species.Hang + 0.7f * h.Droop) + (points[parts] - points[0]).Normalized() * Next(0.25f, 0.9f) + new Vector3(Next(-0.35f, 0.35f), 0, Next(-0.35f, 0.35f))).Normalized();
            var side = hang.Cross(new Vector3(Next(-1, 1), Next(-0.3f, 0.3f), Next(-1, 1)).Normalized()).Normalized();
            // Inside and below the crown is in its own shade.
            var light = Mathf.Clamp(0.18f + 0.62f * out_.Length() + 0.22f * out_.Y, 0.15f, 1);
            cards.Add(new(root + new Vector3(0, 0.05f, 0), hang, side, species.Twig * Next(0.72f, 1.28f) * Mathf.Lerp(0.75f, 1.15f, Mathf.Clamp(h.Droop / 1.35f, 0, 1)), random.Next(4), light, Next(0, 1),
                (out_ with { Y = out_.Y * 0.7f + 0.25f }).Normalized(), Next(0, 1)));
        }
    }

    /// <summary>The wood of a variant and its leaves, which need another material. Level 0 is the finest, 2 the simplest.</summary>
    private static (ModelBuilder.Shape Wood, ModelBuilder.Shape Leaves) Shapes(Species species, Tree tree, int level)
    {
        var wood = new ModelBuilder();
        foreach (var limb in tree.Limbs)
        {
            if (limb.Order > (level == 0 ? 2 : level == 1 ? 1 : 0)) continue;
            if (limb.Order == 0) wood.Use(species.Bark, species.Low);
            else wood.Use(Mat.RoughBark, species.Branch, open: 0.7f);
            var sides = (limb.Order, level) switch { (0, 0) => 12, (0, 1) => 7, (0, _) => 4, (1, 0) => 5, _ => 3 };
            var points = level switch { 0 => limb.Points, 1 => limb.Points.Where((_, i) => i % 2 == 0).ToArray(), _ => limb.Points.Where((_, i) => i % 7 == 0).ToArray() };
            if (limb.Order == 0 && level == 0)
            {
                // The foot of the trunk is wider.
                wood.Tube([limb.Points[0], limb.Points[0].Lerp(limb.Points[1], 0.5f)], limb.Radius * 1.55f, sides, caps: false, endRadius: limb.Radius * 1.08f);
            }
            if (limb.Order == 0 && species.Low != species.High)
            {
                // The colour changes in one piece of the trunk, about a third up.
                var third = Math.Max(1, points.Length / 3);
                float RadiusAt(int i) => Mathf.Lerp(limb.Radius, limb.EndRadius, (float)i / (points.Length - 1));
                wood.Tube(points[..(third + 1)], limb.Radius, sides, caps: false, endRadius: RadiusAt(third));
                wood.Use(species.Bark, species.High);
                wood.Tube(points[third..], RadiusAt(third), sides, caps: false, endRadius: limb.EndRadius);
            }
            else wood.Tube(points, limb.Radius, sides, caps: false, endRadius: limb.EndRadius);
        }

        // Fewer cards further away, and larger ones, so that the crown stays as dense as it was. They keep their places.
        // A wide card shows two or four twigs, so that the leaves do not grow with it.
        // One twig has the same width for its length at every level, or the leaves would look stretched.
        var (share, longer, shown) = level switch { 0 => (1f, 1f, 1), 1 => (0.4f, 0.97f, 2), _ => (0.086f, 1.15f, 4) };
        const float slim = 0.36f;
        var (vertices, normals, uvs, uvs2, colours, indices) = (new List<Vector3>(), new List<Vector3>(), new List<Vector2>(), new List<Vector2>(), new List<Color>(), new List<int>());
        foreach (var card in tree.Cards)
        {
            if (card.Rank > share) continue;
            var (length, width) = (card.Length * longer, card.Length * longer * slim * shown);
            var root = card.Root - card.Down * (length - card.Length) * 0.4f;
            var first = vertices.Count;
            // Two pieces, so that a twig can bend; one is enough further away.
            var pieces = level == 0 ? 2 : 1;
            for (var i = 0; i <= pieces; i++)
            {
                var t = (float)i / pieces;
                var at = root + card.Down * length * t + Vector3.Down * 0.12f * length * t * t;
                foreach (var s in new[] { -0.5f, 0.5f })
                {
                    vertices.Add(at + card.Side * s * width);
                    // Like the surface of the crown, so that the whole tree is lit as one body.
                    normals.Add((card.Out * 1.1f + card.Side.Cross(card.Down) * 0.2f + card.Side * s * 0.5f).Normalized());
                    uvs.Add(new((card.Twig / shown * shown + (s + 0.5f) * shown) / 4, t));
                    uvs2.Add(new(t, 0));
                    colours.Add(new(card.Light, card.Warm, 0));
                }
            }
            for (var i = 0; i < pieces; i++) indices.AddRange([first + 2 * i, first + 2 * i + 1, first + 2 * i + 3, first + 2 * i, first + 2 * i + 3, first + 2 * i + 2]);
        }
        return (wood.ToShape(), new([.. vertices], [.. normals], [.. uvs], [.. uvs2], [.. colours], new byte[vertices.Count * 4], [.. indices]));
    }

    // ---- Computing beforehand

    private sealed record Made(Tree Tree, (ModelBuilder.Shape Wood, ModelBuilder.Shape Leaves)[] Levels);

    private static readonly ConcurrentDictionary<int, Made> Ready = [];

    private static Made Make(int row)
    {
        var tree = Grow(Rows[row].Species, Rows[row].Habit);
        return new(tree, [.. Enumerable.Range(0, 3).Select(level => Shapes(Rows[row].Species, tree, level))]);
    }

    /// <summary>Grows the trees that are needed, so that the main thread does not have to. For the background.</summary>
    public static void Prepare(IEnumerable<string> species)
    {
        var wanted = species.ToHashSet();
        Parallel.For(0, Rows.Length, row =>
        {
            if (wanted.Contains(Rows[row].Species.Name)) Ready.GetOrAdd(row, Make);
        });
    }

    // ---- For the main thread

    private const string Folder = "res://assets/trees/";
    private const int CellWidth = 160, CellHeight = 280, Sides = 8;

    /// <summary>The far pictures of all trees are one sheet with two columns of rows.</summary>
    private static int RowsInSheet => (Rows.Length + 1) / 2;

    private static readonly LodKind[] Kinds = [.. Enumerable.Range(0, Rows.Length).Select(row => new LodKind(() => Load(row)))];

    /// <summary>A tree from the full model to a flat picture.</summary>
    private static LodModel Load(int row)
    {
        var species = Rows[row].Species;
        if (!Ready.TryRemove(row, out var made)) made = Make(row);
        var levels = new List<LodLevel>();
        var first = Graphics.SkipsFinest ? 1 : 0;
        // The picture was taken of the finest tree. Once its details are as small as a pixel it looks better than a tree of few large
        // leaves, and costs next to nothing. Only the shadow still comes from a model.
        var early = Graphics.Current.HasWildGround && ResourceLoader.Exists(Folder + "far.png");
        for (var level = first; level < 3; level++)
        {
            var (near, far) = (level == first ? 0 : species.Bands[level - 1], species.Bands[level]);
            if (early && level == 2)
            {
                levels.Add(new(ToMesh(species, made.Levels[level], near, far), near, far, true, OnlyShadow: true));
                continue;
            }
            // The shadow comes from the next simpler tree, because nobody can count its leaves.
            levels.Add(new(ToMesh(species, made.Levels[level], near, far), near, far, true, ShadowMesh: level < 2 ? ToMesh(species, made.Levels[level + 1], near, far) : null));
        }
        if (ResourceLoader.Exists(Folder + "far.png")) levels.Add(FarLevel(species.Bands[early ? 1 : 2], Graphics.Last(Graphics.Seen(species.Seen))));
        return new LodModel([.. levels]);
    }

    private static ArrayMesh ToMesh(Species species, (ModelBuilder.Shape Wood, ModelBuilder.Shape Leaves) shapes, float near, float far)
    {
        var material = Materials.Of("foliage", near, far, species.Name);
        material.SetShaderParameter("twigs", Materials.Picture($"{Folder}{species.Name}_twigs.png"));
        material.SetShaderParameter("tilts", Materials.Picture($"{Folder}{species.Name}_twigs_normal.png"));
        material.SetShaderParameter("through", species.Through);
        return shapes.Leaves.ToMesh(material, shapes.Wood.ToMesh(Materials.Of("surface", near, far)));
    }

    private static readonly Dictionary<ShaderMaterial, LodLevel> Far = [];

    /// <summary>Lets go of what belongs to settings that the player has changed.</summary>
    public static void Forget() => Far.Clear();

    /// <summary>One card for all trees that become pictures at the same distance. The shader gives it the size of the tree.</summary>
    private static LodLevel FarLevel(float near, float far)
    {
        var material = Materials.Of("impostor", near, far);
        if (Far.TryGetValue(material, out var known)) return known;
        material.SetShaderParameter("pictures", Materials.Picture(Folder + "far.png"));
        material.SetShaderParameter("picture_normals", Materials.Picture(Folder + "far_normal.png"));
        material.SetShaderParameter("rows", RowsInSheet);
        material.SetShaderParameter("heights", Enumerable.Range(0, 64).Select(row => row < Rows.Length ? PictureHeight(Rows[row].Habit) : 1).ToArray());
        Vector3[] vertices = [new(-0.5f, 0, 0), new(0.5f, 0, 0), new(0.5f, 1, 0), new(-0.5f, 1, 0)];
        var mesh = new ModelBuilder.Shape(vertices, [.. vertices.Select(_ => Vector3.Back)], [new(0, 1), new(1, 1), new(1, 0), new(0, 0)],
            new Vector2[4], [.. vertices.Select(_ => Colors.White)], new byte[16], [0, 1, 2, 0, 2, 3]).ToMesh(material);
        mesh.CustomAabb = new Aabb(new Vector3(-8, -1, -8), new Vector3(16, 30, 16));
        return Far[material] = new(mesh, near, far, false, Still: true);
    }

    /// <summary>Metres that the picture of a tree shows from the bottom to the top. Its width follows from that.</summary>
    private static float PictureHeight(Habit h)
    {
        // The branches, the twigs at their ends and how far the trunks lean.
        var across = 2 * (h.CrownWidth * 1.15f + 0.9f + (h.Trunks > 1 ? 0.65f : 0.4f) * h.Lean * h.Height);
        return Math.Max(h.Height * 1.05f + 1, across * CellHeight / CellWidth);
    }

    /// <summary>
    /// Takes the pictures for the far level from the near one: colours without light, and normals, from eight sides.
    /// Run it again after every change to the trees: --bake-trees.
    /// </summary>
    public static async Task Bake(Node parent)
    {
        const int sharper = 4;
        foreach (var normals in new[] { false, true })
        {
            var atlas = Image.CreateEmpty(CellWidth * Sides * 2, CellHeight * RowsInSheet, false, Image.Format.Rgba8);
            var view = new SubViewport { Size = new Vector2I(CellWidth * sharper, CellHeight * sharper), TransparentBg = true, OwnWorld3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
            parent.AddChild(view);
            var camera = new Camera3D { Projection = Camera3D.ProjectionType.Orthogonal, KeepAspect = Camera3D.KeepAspectEnum.Height, Near = 0.1f, Far = 100 };
            view.AddChild(camera);
            view.AddChild(new WorldEnvironment
            {
                Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color, AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = Colors.White, TonemapMode = Godot.Environment.ToneMapper.Linear },
            });
            for (var row = 0; row < Rows.Length; row++)
            {
                var (species, height) = (Rows[row].Species, PictureHeight(Rows[row].Habit));
                var made = Make(row);
                GD.Print($"{species.Name} {row}: {string.Join(", ", made.Levels.Select(l => l.Wood.Triangles + l.Leaves.Triangles))} triangles");
                var tree = new MeshInstance3D { Mesh = ToMesh(species, made.Levels[0], 0, 0) };
                for (var surface = 0; surface < 2; surface++)
                {
                    var material = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/bake.gdshader") };
                    material.SetShaderParameter("normals", normals);
                    material.SetShaderParameter("leaves", surface == 1);
                    material.SetShaderParameter("dark_foot", species.Bark == Mat.BirchBark);
                    material.SetShaderParameter("noise", GD.Load<Texture2D>("res://assets/materials/noise.png"));
                    material.SetShaderParameter("twigs", GD.Load<Texture2D>($"{Folder}{species.Name}_twigs.png"));
                    tree.SetSurfaceOverrideMaterial(surface, material);
                }
                view.AddChild(tree);
                camera.Size = height;
                for (var side = 0; side < Sides; side++)
                {
                    var direction = new Vector3(Mathf.Sin(Mathf.Tau * side / Sides), 0, Mathf.Cos(Mathf.Tau * side / Sides));
                    camera.LookAtFromPosition(direction * 40 + new Vector3(0, height / 2 - 0.5f, 0), new Vector3(0, height / 2 - 0.5f, 0));
                    for (var i = 0; i < 3; i++) await parent.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                    var picture = view.GetTexture().GetImage();
                    picture.Convert(Image.Format.Rgba8);
                    if (!normals) Deepen(picture);
                    picture.FixAlphaEdges();
                    picture.Resize(CellWidth, CellHeight, Image.Interpolation.Lanczos);
                    atlas.BlitRect(picture, new Rect2I(0, 0, CellWidth, CellHeight), new Vector2I((side + row / RowsInSheet * Sides) * CellWidth, row % RowsInSheet * CellHeight));
                }
                tree.Free();
            }
            view.QueueFree();
            atlas.FixAlphaEdges();
            if (normals) atlas.Convert(Image.Format.Rgb8);
            var file = ProjectSettings.GlobalizePath($"{Folder}far{(normals ? "_normal" : "")}.png");
            GD.Print($"{file}: {atlas.SavePng(file)}");
        }
    }

    /// <summary>
    /// Makes dark places darker and bright ones brighter. In the near models twigs throw shadows on each other, which a flat picture
    /// cannot do.
    /// </summary>
    private static void Deepen(Image picture)
    {
        const float contrast = 1.45f;
        var data = picture.GetData();
        var (sum, count) = (0.0, 0);
        double Light(int i) => (0.3 * data[i] + 0.6 * data[i + 1] + 0.1 * data[i + 2]) / 255;
        for (var i = 0; i < data.Length; i += 4)
            if (data[i + 3] > 128) (sum, count) = (sum + Light(i), count + 1);
        if (count == 0) return;
        var mean = sum / count;
        for (var i = 0; i < data.Length; i += 4)
        {
            if (data[i + 3] == 0) continue;
            var factor = Math.Pow(Math.Max(Light(i), 0.004) / mean, contrast - 1);
            for (var k = 0; k < 3; k++) data[i + k] = (byte)Math.Min(255, data[i + k] * factor);
        }
        picture.SetData(picture.GetWidth(), picture.GetHeight(), false, Image.Format.Rgba8, data);
    }
}
