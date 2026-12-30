using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Weltgleis.Core.Looks;
using Weltgleis.Core.Signalling;

namespace Weltgleis.Game.Models;

/// <summary>
/// Signals of every kind, put together from what the rules and the looks of a country say: shields with lamps, boards, and what carries
/// them. See docs/models.md for the photos and measures. The origin is at the height of the rails, and +Z points to the approaching train.
/// </summary>
internal static class SignalModel
{
    /// <summary>A shield with its lamps.</summary>
    /// <param name="Middle">Metres above the rails.</param>
    /// <param name="X">Metres to the right, only where parts hang side by side.</param>
    public sealed record Head(ShieldStyle Style, float Middle, float X = 0);

    public sealed record Board(BoardStyle Style, float Middle, float X = 0);

    /// <summary>A bar from above that something hangs on.</summary>
    public sealed record Rod(float Low, float High, float X = 0, float Reach = 0);

    /// <summary>All parts of a signal.</summary>
    /// <param name="Name">Height of the plate with the name, or null.</param>
    /// <param name="Stripes">Height of the lower end of the mast plate, or null.</param>
    /// <param name="Low">Whether it is a small one close to the ground.</param>
    public sealed record Parts(IReadOnlyList<Head> Heads, IReadOnlyList<Board> Boards, IReadOnlyList<Rod> Rods, float? Name, float? Stripes, float? MastTop, bool Low, Stripe[] Plate)
    {
        private static string Describe(ShieldStyle s) => FormattableString.Invariant($"{s.Width}x{s.Height} {s.CutTop} {s.CutBottom} ")
            + string.Join(" ", s.Lamps.Select(l => (l.At, l.Radius)).Concat(s.Dark.Select(d => (d[..2], d[2]))).Select(l => FormattableString.Invariant($"{l.Item1[0]}/{l.Item1[1]}/{l.Item2}")));

        /// <summary>The same for signals that look the same, so that they share a model.</summary>
        public string Key => string.Join(";", Heads.Select(h => FormattableString.Invariant($"{Describe(h.Style)},{h.Middle:0.00},{h.X:0.00}")))
            + "|" + string.Join(";", Boards.Select(b => FormattableString.Invariant($"{b.Style},{b.Middle:0.00},{b.X:0.00}")))
            + "|" + string.Join(";", Rods.Select(r => FormattableString.Invariant($"{r.Low:0.00},{r.High:0.00},{r.X:0.00},{r.Reach:0.00}")))
            + FormattableString.Invariant($"|{Name:0.00}|{Stripes:0.00}|{MastTop:0.00}|{Low}");
    }

    // The shield of a main signal is 0.6 m x 1.53 m; the rest is estimated from photos.
    public const float FrontOfShield = 0.02f, BoardWidth = 0.6f, BoardHeight = 0.7f;
    public const float NameInFront = MastBehind + MastRadius + 0.02f;
    private const float Ground = -0.6f, MastRadius = 0.062f, MastBehind = -0.17f;
    private const float SeenFrom = 2500;

    private static readonly Color Black = new(0.13f, 0.13f, 0.135f), Shield = new(0.17f, 0.17f, 0.175f), Post = new(0.38f, 0.41f, 0.37f), Zinc = new(0.62f, 0.64f, 0.65f);
    private static readonly Color White = new(0.9f, 0.9f, 0.88f), Concrete = new(0.62f, 0.61f, 0.58f), Box = new(0.66f, 0.68f, 0.66f), Cable = new(0.07f, 0.07f, 0.07f);

    private static readonly Dictionary<string, LodKind> Kinds = [];

    /// <summary>The model for these parts. For the main thread.</summary>
    public static LodKind KindOf(Parts parts)
    {
        if (!Kinds.TryGetValue(parts.Key, out var kind))
            Kinds[parts.Key] = kind = new(() => LodModel.Of("surface", level => Build(parts, level), 3, 32, 110, Graphics.Last(SeenFrom)));
        return kind;
    }

    /// <summary>The colours of plates and boards, as faded paint and not as light.</summary>
    private static Color Painted(string name) => name switch
    {
        "red" => new(0.72f, 0.07f, 0.06f),
        "yellow" => new(0.93f, 0.72f, 0.08f),
        "green" => new(0.1f, 0.5f, 0.25f),
        "white" => White,
        _ => new(0.06f, 0.06f, 0.065f),
    };

    public static ModelBuilder.Shape Build(Parts parts, int level)
    {
        var to = new ModelBuilder();
        var fine = level == 0;
        if (parts.MastTop is { } top)
        {
            if (parts.Low) LowFoot(to, top, level);
            else Mast(to, parts, top, level);
        }
        to.Use(Mat.Zinc, Zinc, 0.3f);
        foreach (var rod in parts.Rods)
        {
            to.Box(new Vector3(rod.X, (rod.Low + rod.High) / 2, -0.15f), new Vector3(0.09f, rod.High - rod.Low, 0.09f), fine ? 0.008f : 0);
            if (rod.Reach > 0) to.Box(new Vector3(rod.X, rod.High - 0.05f, -rod.Reach / 2 - 0.1f), new Vector3(0.09f, 0.09f, rod.Reach), fine ? 0.008f : 0);
        }
        foreach (var head in parts.Heads) AddHead(to, head, parts.Low, level);
        foreach (var board in parts.Boards) AddBoard(to, board, level);
        return to.ToShape();
    }

    /// <summary>A small signal stands on a block of concrete in the ballast.</summary>
    private static void LowFoot(ModelBuilder to, float top, int level)
    {
        to.Use(Mat.Concrete, Concrete, 0.5f, 0.9f);
        to.Box(new Vector3(0, -0.4f, MastBehind), new Vector3(0.4f, 0.55f, 0.4f), level < 2 ? 0.02f : 0);
        to.Use(Mat.Paint, Post, 0.5f);
        to.Tube([new(0, -0.15f, MastBehind), new(0, top, MastBehind)], 0.05f, level switch { 0 => 14, 1 => 8, _ => 4 });
        if (level < 2) to.Box(new Vector3(0, -0.11f, MastBehind), new Vector3(0.24f, 0.02f, 0.24f), level == 0 ? 0.003f : 0);
    }

    private static void Mast(ModelBuilder to, Parts parts, float top, int level)
    {
        var fine = level == 0;
        // ---- Foundation, foot and mast
        to.Use(Mat.Concrete, Concrete, 0.5f, 0.9f);
        to.Box(new Vector3(0, (Ground - 0.4f + -0.2f) / 2, MastBehind), new Vector3(0.7f, -0.2f - Ground + 0.4f, 0.7f), level < 2 ? 0.03f : 0);
        to.Use(Mat.Paint, Post, 0.5f);
        const float foot = 0.75f; // m, up to where the legs of the foot meet
        if (level < 2)
        {
            foreach (var x in new[] { -1f, 1f })
                foreach (var z in new[] { -1f, 1f })
                {
                    var (low, high) = (new Vector3(x * 0.2f, -0.2f, MastBehind + z * 0.17f), new Vector3(x * 0.055f, foot, MastBehind + z * 0.055f));
                    to.Bar(Outline2D.Of(x * z > 0 ? [new(0, 0), new(-0.06f * x, 0), new(-0.06f * x, 0.007f * z), new(0, 0.007f * z)] : [new(0, 0.007f * z), new(-0.06f * x, 0.007f * z), new(-0.06f * x, 0), new(0, 0)]), low, high, Vector3.Forward);
                    to.Bar(Outline2D.Rectangle(0.007f, 0.06f), low, high, Vector3.Forward);
                    to.Box(low + new Vector3(0, 0.012f, 0), new Vector3(0.13f, 0.024f, 0.13f), fine ? 0.004f : 0);
                    if (fine) to.Tube([low + new Vector3(x * 0.035f, 0.02f, z * 0.035f), low + new Vector3(x * 0.035f, 0.075f, z * 0.035f)], 0.011f, 6);
                }
            foreach (var y in new[] { 0.12f, 0.42f })
            {
                var half = Mathf.Lerp(0.2f, 0.055f, (y + 0.2f) / (foot + 0.2f));
                foreach (var z in new[] { -1f, 1f }) to.Box(new Vector3(0, y, MastBehind + z * half * 0.85f), new Vector3(2 * half, 0.05f, 0.007f));
                foreach (var x in new[] { -1f, 1f }) to.Box(new Vector3(x * half, y, MastBehind), new Vector3(0.007f, 0.05f, 2 * half * 0.85f));
            }
        }
        to.Tube([new(0, level < 2 ? 0.35f : -0.2f, MastBehind), new(0, top, MastBehind)], MastRadius, level switch { 0 => 20, 1 => 10, _ => 5 });
        if (level < 2) to.Lathe(new Vector3(0, foot - 0.04f, MastBehind), Vector3.Up, [new(0.062f, 0), new(0.085f, 0), new(0.085f, 0.06f), new(0.062f, 0.075f)], fine ? 20 : 10);

        // ---- Plates: what to do when the signal stays at stop, and the name; its letters are a label of their own
        var clamps = new List<float>();
        if (parts.Stripes is { } plate)
            foreach (var stripe in parts.Plate)
            {
                var length = (float)stripe.Height;
                to.Use(Mat.Sheet, Painted(stripe.Colour), 0.25f);
                to.Box(new Vector3(0, plate + length / 2, MastBehind + MastRadius + 0.012f), new Vector3(0.14f, length - 0.004f, 0.005f), fine ? 0.0015f : 0);
                clamps.Add(plate + length / 2);
                plate += length;
            }
        if (parts.Name is { } name)
        {
            to.Use(Mat.Sheet, White, 0.35f);
            to.Box(new Vector3(0, name, MastBehind + MastRadius + 0.014f), new Vector3(0.24f, 0.3f, 0.005f), fine ? 0.0015f : 0);
            clamps.AddRange([name - 0.11f, name + 0.11f]);
        }
        if (fine)
        {
            to.Use(Mat.Zinc, Zinc, 0.6f);
            foreach (var y in clamps)
            {
                to.Lathe(new Vector3(0, y - 0.012f, MastBehind), Vector3.Up, [new(MastRadius, 0), new(MastRadius + 0.004f, 0), new(MastRadius + 0.004f, 0.024f), new(MastRadius, 0.024f)], 16);
                foreach (var x in new[] { -0.045f, 0.045f }) to.Lathe(new Vector3(x, y, MastBehind + MastRadius + 0.0145f), Vector3.Back, [new(0.008f, 0), new(0.008f, 0.003f), new(0, 0.005f)], 6);
            }
        }
        if (level == 2 || parts.Heads.Count == 0) return;

        // ---- Basket, cable box and cables
        var lowest = parts.Heads.Min(h => h.Middle - (float)h.Style.Height / 2);
        Basket(to, parts.Heads[0].Middle - (float)parts.Heads[0].Style.Height / 2, lowest, fine);
        to.Use(Mat.Paint, Box, 0.3f);
        to.Box(new Vector3(0.0f, 0.95f, MastBehind - 0.16f), new Vector3(0.3f, 0.42f, 0.17f), fine ? 0.012f : 0);
        to.Use(Mat.Rubber, Cable);
        to.Tube([new(0.06f, 1.16f, MastBehind - 0.13f), new(0.045f, 1.4f, MastBehind - 0.075f), new(0.045f, top - 1, MastBehind - 0.075f), new(0.09f, top - 0.6f, MastBehind - 0.09f), new(0.1f, top - 0.1f, MastBehind - 0.06f)], 0.013f, fine ? 8 : 4, caps: false);
        to.Tube([new(-0.05f, 0.74f, MastBehind - 0.16f), new(-0.06f, 0.2f, MastBehind - 0.2f), new(-0.1f, -0.7f, MastBehind - 0.26f)], 0.018f, fine ? 8 : 4, caps: false);
    }

    /// <summary>A sheet with cut corners and a folded edge, with the housings of the lamps behind it. Small signals are one box.</summary>
    private static void AddHead(ModelBuilder to, Head head, bool low, int level)
    {
        var fine = level == 0;
        var style = head.Style;
        var (w, h, up, down) = ((float)style.Width / 2, (float)style.Height / 2, (float)style.CutTop, (float)style.CutBottom);
        var corners = new List<Vector2>();
        if (down > 0) corners.AddRange([new(-w, -h + down), new(-w + down, -h), new(w - down, -h), new(w, -h + down)]);
        else corners.AddRange([new(-w, -h), new(w, -h)]);
        if (up > 0) corners.AddRange([new(w, h - up), new(w - up, h), new(-w + up, h), new(-w, h - up)]);
        else corners.AddRange([new(w, h), new(-w, h)]);
        var at = new Vector3(head.X, head.Middle, 0);
        to.Use(Mat.Paint, Shield, 0.12f);
        to.Bar(Outline2D.Of([.. corners], fine ? 0.012f : 0), at + new Vector3(0, 0, low ? -0.24f : -0.02f), at + new Vector3(0, 0, FrontOfShield), Vector3.Up, fine ? 0.004f : 0);
        var lamps = style.Lamps.Select(l => (At: new Vector2((float)l.At[0], (float)l.At[1]), Radius: (float)l.Radius))
            .Concat(style.Dark.Select(d => (At: new Vector2((float)d[0], (float)d[1]), Radius: (float)d[2]))).Distinct().ToList();
        if (level < 2 && !low)
        {
            to.Use(Mat.Paint, Black, 0.2f, 0.8f);
            // Each lamp has a housing of its own on the back.
            foreach (var lamp in lamps)
            {
                var deep = lamp.Radius > 0.05f ? 0.2f : 0.14f;
                to.Lathe(at + new Vector3(lamp.At.X, lamp.At.Y, -0.02f), Vector3.Forward, [new(lamp.Radius * 1.25f, 0), new(lamp.Radius * 1.25f, deep * 0.8f), new(lamp.Radius * 0.9f, deep), new(0, deep)], fine ? 14 : 8);
            }
            to.Use(Mat.Zinc, Zinc, 0.4f);
            foreach (var y in new[] { -0.65f, 0.05f, 0.65f }) to.Box(at + new Vector3(0, y * h, -0.045f), new Vector3(2 * w - 0.08f, 0.05f, 0.03f), fine ? 0.004f : 0);
        }
        foreach (var lamp in lamps) Hood(to, at + new Vector3(lamp.At.X, lamp.At.Y, FrontOfShield), lamp.Radius, level);
        if (!fine) return;
        to.Use(Mat.Paint, Shield, 0.3f);
        foreach (var x in new[] { -w + 0.03f, w - 0.03f })
            for (var y = -h + down + 0.05f; y < h - up; y += 0.36f) to.Lathe(at + new Vector3(x, y, FrontOfShield), Vector3.Back, [new(0.009f, 0), new(0.0085f, 0.004f), new(0, 0.006f)], 8);
    }

    /// <summary>A sheet with a figure, or a box if it is black, because then the figure shines.</summary>
    private static void AddBoard(ModelBuilder to, Board board, int level)
    {
        var fine = level == 0;
        var at = new Vector3(board.X, board.Middle, 0);
        if (board.Style.Shape == "triangle")
        {
            // Standing on its tip, with a dark rim.
            foreach (var (size, depth, colour) in new[] { (1f, 0.012f, board.Style.Text), (0.88f, 0.016f, board.Style.Background) })
            {
                to.Use(Mat.Sheet, Painted(colour), 0.2f);
                to.Bar(Outline2D.Of([new(0, -0.42f * size), new(0.46f * size, 0.4f * size - 0.02f), new(-0.46f * size, 0.4f * size - 0.02f)], fine ? 0.02f : 0), at, at + new Vector3(0, 0, depth), Vector3.Up);
            }
        }
        else if (board.Style.Background == "black")
        {
            to.Use(Mat.Paint, Black, 0.15f);
            to.Box(at + new Vector3(0, 0, -0.07f), new Vector3(BoardWidth, BoardHeight, 0.18f), fine ? 0.01f : 0);
            if (level < 2) to.Box(at + new Vector3(0, BoardHeight / 2 + 0.006f, 0.07f), new Vector3(BoardWidth + 0.02f, 0.012f, 0.16f));
        }
        else
        {
            to.Use(Mat.Sheet, Painted(board.Style.Background), 0.2f);
            to.Box(at + new Vector3(0, 0, 0.01f), new Vector3(BoardWidth, BoardHeight, 0.012f), fine ? 0.003f : 0);
        }
        if (level == 2) return;
        to.Use(Mat.Zinc, Zinc, 0.3f);
        foreach (var y in new[] { -0.15f, 0.15f }) to.Box(at + new Vector3(0, y + 0.1f, -0.05f), new Vector3(0.36f, 0.04f, 0.09f), fine ? 0.004f : 0);
    }

    /// <summary>The rim around a lens and the roof over it that keeps the sun out.</summary>
    private static void Hood(ModelBuilder to, Vector3 at, float r, int level)
    {
        var sides = level switch { 0 => 28, 1 => 12, _ => 6 };
        to.Use(Mat.Paint, Black, 0.1f);
        to.Lathe(at, Vector3.Back, [new(r * 1.32f, 0), new(r * 1.32f, 0.014f), new(r * 1.05f, 0.018f), new(r * 1.02f, 0.006f)], sides);
        // The lens: dark glass, slightly curved. What shines is added by whoever knows the aspect.
        to.Use(Mat.Glass, new Color(0.09f, 0.1f, 0.1f));
        to.Lathe(at, Vector3.Back, [new(r * 1.03f, 0.004f), new(r * 0.7f, 0.011f), new(r * 0.3f, 0.015f), new(0, 0.016f)], sides);
        if (level == 2 && r < 0.05f) return;
        // Longest at the top, gone below the middle; seen from both sides.
        to.Use(Mat.Paint, Black, 0.1f, 0.75f);
        var length = r * 3.1f;
        var steps = level switch { 0 => 22, 1 => 10, _ => 5 };
        const float open = 2.05f; // radians from the top to each side
        foreach (var inside in new[] { false, true })
        {
            var radius = r * 1.3f - (inside ? 0.004f : 0);
            var last = (-1, -1);
            for (var i = 0; i <= steps; i++)
            {
                var angle = Mathf.Lerp(-open, open, (float)i / steps);
                var out_ = new Vector3(Mathf.Sin(angle), Mathf.Cos(angle), 0);
                var reach = length * Mathf.Pow(Mathf.Max(0, Mathf.Cos(angle / open * Mathf.Pi / 2)), 0.6f);
                // It opens a little towards the front.
                var now = (to.Vertex(at + out_ * radius, inside ? -out_ : out_, new(radius * angle, 0)),
                    to.Vertex(at + out_ * radius * 1.06f + new Vector3(0, 0, reach), inside ? -out_ : out_, new(radius * angle, reach), 0.6f));
                if (i > 0) to.Quad(last.Item1, last.Item2, now.Item2, now.Item1);
                last = now;
            }
        }
    }

    /// <summary>Rungs up the mast, and behind the shield a small platform with a railing.</summary>
    private static void Basket(ModelBuilder to, float bottom, float lowest, bool fine)
    {
        var sides = fine ? 8 : 4;
        to.Use(Mat.Zinc, Zinc, 0.35f);
        for (var y = 1.5f; y < lowest - 0.2f; y += 0.3f)
            to.Tube([new(-0.17f, y + 0.02f, MastBehind - 0.05f), new(-0.17f, y, MastBehind - 0.05f), new(0.17f, y, MastBehind - 0.05f), new(0.17f, y + 0.02f, MastBehind - 0.05f)], 0.01f, sides);
        var floor = bottom - 0.12f;
        var (back, w) = (MastBehind - 0.62f, 0.3f);
        // The floor is a grating of flat bars.
        for (var i = 0; i <= (fine ? 14 : 5); i++)
        {
            var z = Mathf.Lerp(MastBehind - 0.07f, back, i / (fine ? 14f : 5f));
            to.Box(new Vector3(0, floor, z), new Vector3(2 * w, 0.025f, fine ? 0.005f : 0.03f));
        }
        foreach (var x in new[] { -w, w })
        {
            to.Box(new Vector3(x, floor, (MastBehind + back) / 2), new Vector3(0.04f, 0.05f, MastBehind - back), fine ? 0.004f : 0);
            to.Tube([new(x, floor, back), new(x, floor + 1.05f, back)], 0.016f, sides);
            to.Tube([new(x, floor + 1.05f, back), new(x, floor + 1.05f, MastBehind + 0.1f)], 0.016f, sides);
            to.Tube([new(x, floor + 0.55f, back), new(x, floor + 0.55f, MastBehind + 0.1f)], 0.012f, sides);
        }
        to.Tube([new(-w, floor + 1.05f, back), new(w, floor + 1.05f, back)], 0.016f, sides);
        to.Tube([new(-w, floor + 0.55f, back), new(w, floor + 0.55f, back)], 0.012f, sides);
        foreach (var x in new[] { -0.07f, 0.07f }) to.Tube([new(x, floor - 0.02f, back + 0.1f), new(x * 0.8f, floor - 0.55f, MastBehind - 0.05f)], 0.014f, sides);
    }
}
