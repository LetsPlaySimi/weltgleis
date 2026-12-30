using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Weltgleis.Core.Looks;
using Weltgleis.Core.Network;

namespace Weltgleis.Game.Models;

/// <summary>The kinds of masts that stand beside German lines, see docs/models.md.</summary>
internal enum MastForm { Batten, Lattice, Concrete, Beam }

/// <summary>
/// Overhead line masts with their foundation, the cantilever with its insulators, and the plate with the number. The origin is
/// at the height of the rails; the track is on the side of -X. Dimensions without a source are estimated from photos.
/// </summary>
internal static class MastModel
{
    private const float Ground = -0.6f, FoundationTop = -0.15f, Height = 8;

    private static readonly Color Green = new(0.4f, 0.49f, 0.39f), Grey = new(0.55f, 0.57f, 0.56f), Concrete = new(0.64f, 0.63f, 0.6f), Rusty = new(0.3f, 0.2f, 0.15f);
    private static readonly Color Pipe = new(0.74f, 0.75f, 0.76f), Fitting = new(0.6f, 0.61f, 0.62f), Porcelain = new(0.27f, 0.12f, 0.08f), Silicone = new(0.42f, 0.44f, 0.47f);
    private static readonly Color White = new(0.9f, 0.9f, 0.87f);

    /// <summary>The mast alone. In green paint, or in bare rust for old lattice masts.</summary>
    public static ModelBuilder.Shape Mast(MastForm form, bool rusty, int level)
    {
        var to = new ModelBuilder();
        void Steel(float runs) => to.Use(rusty ? Mat.Rust : Mat.Paint, rusty ? Rusty : form == MastForm.Beam ? Grey : Green, runs);
        var bevel = level == 0 ? 0.004f : 0;

        // The foundation looks out of the ground, a little askew and with worn edges.
        to.Use(Mat.Concrete, Concrete, 0.55f, 0.9f);
        var block = form switch { MastForm.Lattice => new Vector2(1.0f, 0.9f), MastForm.Concrete => new Vector2(0.75f, 0.75f), _ => new Vector2(0.8f, 0.7f) };
        to.Box(new Vector3(0, (Ground - 0.5f + FoundationTop) / 2, 0), new Vector3(block.X, FoundationTop - Ground + 0.5f, block.Y), level < 2 ? 0.03f : 0);

        switch (form)
        {
            case MastForm.Batten:
                Steel(0.55f);
                BattenMast(to, level, bevel);
                break;
            case MastForm.Lattice:
                Steel(0.6f);
                LatticeMast(to, level);
                break;
            case MastForm.Beam:
                Steel(0.5f);
                if (level < 2)
                {
                    // HEB 200, on a base plate.
                    to.Bar(HBeam(0.2f, 0.2f, 0.009f, 0.015f, level == 0 ? 0.006f : 0), new Vector3(0, FoundationTop, 0), new Vector3(0, Height, 0), Vector3.Forward, bevel);
                    BasePlate(to, 0.42f, 0.42f, level);
                }
                else to.Box(new Vector3(0, (Height + FoundationTop) / 2, 0), new Vector3(0.2f, Height - FoundationTop, 0.2f));
                break;
            default:
                to.Use(Mat.Concrete, Concrete, 0.15f);
                // Spun concrete is hollow, round and tapers by 15 mm per metre in diameter.
                to.Tube([.. Enumerable.Range(0, 9).Select(i => new Vector3(0, Mathf.Lerp(FoundationTop, Height, i / 8f), 0))], 0.2f, level switch { 0 => 24, 1 => 12, _ => 6 }, endRadius: 0.14f);
                break;
        }
        if (level < 2)
        {
            NumberPlate(to, form, level);
            // The wire that takes the current back to the rail.
            to.Use(Mat.Rubber, new Color(0.1f, 0.1f, 0.1f));
            to.Tube([new(-0.16f, 0.4f, 0.12f), new(-0.2f, 0, 0.13f), new(-0.35f, -0.22f, 0.16f), new(-0.9f, -0.3f, 0.2f)], 0.011f, level == 0 ? 6 : 3, caps: false);
        }
        return to.ToShape();
    }

    private static Outline2D HBeam(float width, float height, float web, float flange, float radius)
    {
        var (w, h, t, f) = (width / 2, height / 2, web / 2, flange);
        return Outline2D.Of([new(-w, -h), new(w, -h), new(w, -h + f), new(t, -h + f), new(t, h - f), new(w, h - f), new(w, h), new(-w, h), new(-w, h - f), new(-t, h - f), new(-t, -h + f), new(-w, -h + f)], radius);
    }

    private static float Half(float y, float bottom, float top) => Mathf.Lerp(bottom, top, Mathf.Clamp((y - FoundationTop) / (Height - FoundationTop), 0, 1)) / 2;

    /// <summary>Two channels with flat bars across like a ladder. It gets narrower towards the top.</summary>
    private static void BattenMast(ModelBuilder to, int level, float bevel)
    {
        const float bottom = 0.44f, top = 0.24f, depth = 0.14f, spacing = 0.56f;
        foreach (var side in new[] { -1f, 1f })
        {
            var (foot, head) = (new Vector3(side * bottom / 2, FoundationTop + 0.02f, 0), new Vector3(side * top / 2, Height, 0));
            if (level == 2) to.Bar(Outline2D.Rectangle(0.055f, depth), foot, head, Vector3.Forward);
            else
            {
                // The backs are outside. The outline is turned half around for one of them.
                var outline = Outline2D.Channel(0.06f, depth, 0.007f, 0.01f, level == 0 ? 0.005f : 0);
                if (side > 0) outline = Outline2D.Of([.. outline.Corners.Select(c => -c)], level == 0 ? 0.005f : 0);
                to.Bar(outline, foot, head, Vector3.Forward, bevel);
            }
        }
        for (var y = 0.45f; y < Height - 0.1f; y += spacing * (level == 2 ? 2 : 1))
        {
            var half = Half(y, bottom, top);
            foreach (var z in level < 2 ? [-depth / 2 - 0.004f, depth / 2 + 0.004f] : new[] { 0f })
                to.Box(new Vector3(0, y, z), new Vector3(2 * half + 0.05f, 0.09f, level < 2 ? 0.008f : depth), level == 0 ? 0.003f : 0);
        }
        to.Box(new Vector3(0, Height - 0.06f, 0), new Vector3(top + 0.06f, 0.12f, depth + 0.02f), bevel);
        BasePlate(to, bottom + 0.2f, 0.34f, level);
        if (level > 0) return;
        // Stiffeners between the plate and the channels.
        foreach (var side in new[] { -1f, 1f })
            foreach (var z in new[] { -0.09f, 0.09f })
                to.Bar(Outline2D.Of([new(0, 0), new(0.09f * side, 0), new(0, 0.22f)]), new Vector3(side * (bottom / 2 + 0.03f), FoundationTop + 0.03f, z - 0.004f), new Vector3(side * (bottom / 2 + 0.03f), FoundationTop + 0.03f, z + 0.004f), Vector3.Up);
    }

    private static void BasePlate(ModelBuilder to, float width, float depth, int level)
    {
        to.Box(new Vector3(0, FoundationTop + 0.015f, 0), new Vector3(width, 0.03f, depth), level == 0 ? 0.004f : 0);
        if (level > 0) return;
        foreach (var x in new[] { -1f, 1f })
            foreach (var z in new[] { -1f, 1f })
            {
                var at = new Vector3(x * (width / 2 - 0.05f), FoundationTop + 0.03f, z * (depth / 2 - 0.05f));
                Bolt(to, at, Vector3.Up, 0.022f, 0.02f);
                to.Tube([at, at + new Vector3(0, 0.055f, 0)], 0.012f, 8);
            }
    }

    /// <summary>A hexagonal nut.</summary>
    private static void Bolt(ModelBuilder to, Vector3 at, Vector3 out_, float radius, float height) =>
        to.Bar(Outline2D.Of([.. Enumerable.Range(0, 6).Select(i => Vector2.FromAngle(Mathf.Tau * i / 6) * radius)]), at, at + out_ * height, Math.Abs(out_.Y) > 0.9f ? Vector3.Forward : Vector3.Up, radius * 0.15f);

    /// <summary>Four angles at the corners with diagonal struts, as in Rheydt.</summary>
    private static void LatticeMast(ModelBuilder to, int level)
    {
        const float bottom = 0.56f, top = 0.3f;
        const float leg = 0.07f;
        var outline = Outline2D.Angle(leg, 0.008f, level == 0 ? 0.004f : 0);
        for (var corner = 0; corner < 4; corner++)
        {
            var (x, z) = (corner is 0 or 3 ? -1f : 1f, corner < 2 ? -1f : 1f);
            Vector3 At(float y) => new(x * Half(y, bottom, top), y, z * Half(y, bottom, top));
            if (level == 2)
            {
                to.Bar(Outline2D.Rectangle(0.05f, 0.05f), At(FoundationTop), At(Height), Vector3.Forward);
                continue;
            }
            // The corner of the angle points outwards.
            var turned = Outline2D.Of([.. outline.Corners.Select(c => new Vector2(-x * c.X, z * c.Y)).ToArray() is var c2 && x * z > 0 ? c2.Reverse() : c2], level == 0 ? 0.004f : 0);
            to.Bar(turned, At(FoundationTop), At(Height), Vector3.Forward);
        }
        var panels = level == 2 ? 7 : 14;
        for (var face = 0; face < 4; face++)
        {
            var turn = new Basis(Vector3.Up, face * Mathf.Pi / 2);
            for (var i = 0; i < panels; i++)
            {
                // The panels get lower towards the top, as the mast gets narrower.
                float Level(float t) => Mathf.Lerp(0.15f, Height - 0.35f, 1 - Mathf.Pow(1 - t, 1.15f));
                var (y0, y1) = (Level((float)i / panels), Level((i + 1f) / panels));
                var side = (i + face) % 2 == 0 ? 1f : -1f;
                Vector3 Point(float s, float y) => turn * new Vector3(s * (Half(y, bottom, top) - 0.03f), y, Half(y, bottom, top) - 0.012f);
                if (level < 2) to.Bar(Outline2D.Angle(0.04f, 0.005f), Point(-side, y0), Point(side, y1), turn * Vector3.Forward);
                else to.Bar(Outline2D.Rectangle(0.035f, 0.012f), Point(-side, y0), Point(side, y1), turn * Vector3.Back);
                if (level == 0)
                    foreach (var p in new[] { Point(-side, y0 + 0.02f), Point(side, y1 - 0.02f) }) Bolt(to, p + turn * new Vector3(0, 0, 0.012f), turn * Vector3.Back, 0.013f, 0.01f);
            }
            to.Bar(Outline2D.Rectangle(top - 0.01f, 0.008f), turn * new Vector3(0, Height - 0.3f, top / 2), turn * new Vector3(0, Height, top / 2), turn * Vector3.Back);
        }
    }

    /// <summary>The white plate on the side of the track that tells the mast from others.</summary>
    private static void NumberPlate(ModelBuilder to, MastForm form, int level)
    {
        to.Use(Mat.Sheet, White, 0.3f);
        foreach (var z in new[] { -1f, 1f }) to.Box(new Vector3(0, PlateHeight, z * (PlateOut(form) + 0.004f)), new Vector3(0.22f, 0.32f, 0.004f), level == 0 ? 0.0015f : 0);
    }

    // ---- Cantilever

    /// <summary>
    /// The pipes that carry the wires: a top tube and a diagonal one on insulators, a registration tube below with the arm
    /// that holds the contact wire.
    /// </summary>
    /// <param name="reach">Metres from the mast to the middle of the track.</param>
    /// <param name="hanging">Whether it begins at a post that hangs from a portal, which is then part of the model.</param>
    /// <param name="pushes">Whether the arm holds the wire from the far side of the track.</param>
    public static ModelBuilder.Shape Cantilever(float reach, float contact, float carrier, float stagger, bool pushes, bool porcelain, bool hanging, int level)
    {
        var to = new ModelBuilder();
        var sides = level switch { 0 => 12, 1 => 6, _ => 3 };
        var insulator = porcelain ? Porcelain : Silicone;
        var root = hanging ? -0.07f : -0.17f;
        if (hanging)
        {
            to.Use(Mat.Zinc, Fitting, 0.35f);
            var (low, high) = (contact - 0.2f, (float)Catenary.PortalHeight);
            to.Box(new Vector3(0, (low + high) / 2, 0), new Vector3(0.11f, high - low, 0.11f), level == 0 ? 0.01f : 0);
            if (level < 2) to.Box(new Vector3(0, high - Beam / 2 - 0.02f, 0), new Vector3(0.3f, 0.03f, 0.36f), level == 0 ? 0.005f : 0);
        }
        var hang = new Vector3(-reach, carrier, 0);
        var (top, bottom) = (new Vector3(root, carrier + 0.12f, 0), new Vector3(root, contact - 0.05f, 0));

        // Brackets on the mast.
        if (level < 2)
        {
            to.Use(Mat.Zinc, Fitting, 0.4f);
            foreach (var at in new[] { top, bottom })
            {
                to.Box(at + new Vector3(0.05f, 0, 0), new Vector3(0.08f, 0.1f, 0.3f), level == 0 ? 0.005f : 0);
                to.Box(at + new Vector3(0, 0, 0), new Vector3(0.09f, 0.05f, 0.05f), level == 0 ? 0.004f : 0);
            }
        }
        const float length = 0.36f;
        var peak = hang + new Vector3(0, 0.05f, 0);
        var (topDirection, diagonal) = ((peak - top).Normalized(), (peak - bottom).Normalized());
        Insulator(to, top, topDirection, length, insulator, porcelain, level);
        Insulator(to, bottom, diagonal, length, insulator, porcelain, level);

        to.Use(Mat.Aluminium, Pipe, 0.05f);
        to.Tube([top + topDirection * length, peak], 0.0215f, sides);
        to.Tube([bottom + diagonal * length, peak + diagonal * 0.12f], 0.035f, sides);

        // The registration tube hangs on a wire from the peak and ends beyond the track or before it.
        var start = bottom + diagonal * (bottom.DistanceTo(peak) * 0.36f);
        var arm = new Vector3(-reach + (pushes ? -0.75f : 0.45f), contact + 0.42f, 0);
        to.Tube([start, arm], 0.0215f, sides);
        var clip = new Vector3(-reach + stagger, contact, 0);
        var hinge = clip + new Vector3(pushes ? -0.95f : 0.95f, 0.26f, 0);
        hinge.X = Mathf.Clamp(hinge.X, arm.X, start.X);
        var onTube = start.Lerp(arm, Mathf.InverseLerp(start.X, arm.X, hinge.X));
        to.Tube([hinge, hinge.Lerp(clip, 0.85f) + new Vector3(0, 0.03f, 0), clip + new Vector3(0, 0.02f, 0)], 0.0125f, sides);
        if (level < 2)
        {
            to.Use(Mat.Zinc, Fitting);
            to.Tube([onTube, hinge], 0.012f, sides);
            foreach (var at in new[] { onTube, start, peak, hang })
                to.Box(at, new Vector3(0.075f, 0.075f, 0.055f), level == 0 ? 0.008f : 0);
            to.Box(clip + new Vector3(0, 0.012f, 0), new Vector3(0.03f, 0.03f, 0.06f), level == 0 ? 0.004f : 0);
            to.Use(Mat.Rubber, new Color(0.16f, 0.15f, 0.14f));
            to.Tube([peak, arm + (start - arm) * 0.12f], 0.004f, 3, caps: false);
        }
        return to.ToShape();
    }

    // ---- Portals

    private const float Beam = 0.44f, BeamDepth = 0.28f; // m, the height and depth of the lattice beam, from photos

    /// <summary>One metre of the lattice beam over several tracks, along X with its middle at the origin.</summary>
    public static ModelBuilder.Shape BeamPiece(int level)
    {
        var to = new ModelBuilder { Rail = -(float)Catenary.PortalHeight };
        to.Use(Mat.Paint, Green, 0.35f);
        const float half = Beam / 2, deep = BeamDepth / 2;
        foreach (var y in new[] { -1f, 1f })
            foreach (var z in new[] { -1f, 1f })
            {
                var (from, until) = (new Vector3(-0.5f, y * half, z * deep), new Vector3(0.5f, y * half, z * deep));
                if (level == 2) to.Bar(Outline2D.Rectangle(0.06f, 0.06f), from, until, Vector3.Up, caps: false);
                else
                {
                    // The corner of the angle points outwards.
                    var outline = Outline2D.Angle(0.07f, 0.008f, level == 0 ? 0.004f : 0).Corners.Select(c => new Vector2(z * -c.X, -y * c.Y)).ToArray();
                    to.Bar(Outline2D.Of(z * y > 0 ? outline : [.. outline.Reverse()], level == 0 ? 0.004f : 0), from, until, Vector3.Up, caps: false);
                }
            }
        foreach (var z in new[] { -1f, 1f })
            foreach (var side in new[] { -1f, 1f })
            {
                var (a, b) = (new Vector3(side * 0.5f, -half, z * deep), new Vector3(0, half, z * deep));
                to.Bar(Outline2D.Rectangle(0.045f, 0.012f), a, b, Vector3.Back);
            }
        if (level == 2) return to.ToShape();
        foreach (var y in new[] { -1f, 1f }) to.Bar(Outline2D.Rectangle(0.045f, 0.008f), new Vector3(-0.5f, y * half, -deep * y), new Vector3(0.5f, y * half, deep * y), Vector3.Up);
        return to.ToShape();
    }

    // ---- Kinds for the field of models

    private const float Contact = (float)Catenary.ContactHeight, Carrier = Contact + (float)Catenary.SystemHeight, Stagger = 0.2f;
    private const float SeesMasts = 3000, SeesArms = 1500;

    private static readonly Dictionary<(MastForm, bool), LodKind> Masts = Enum.GetValues<MastForm>().SelectMany(form => new[] { false, true }.Select(rusty => (form, rusty)))
        .ToDictionary(k => k, k => new LodKind(() => LodModel.Of("surface", level => Mast(k.form, k.rusty, level), 3, still: true, 45, 150, Graphics.Last(SeesMasts))));

    /// <summary>By whether they push, have insulators of porcelain and hang from a portal.</summary>
    private static readonly LodKind[] Arms = [.. Enumerable.Range(0, 8).Select(i =>
    {
        var (pushes, porcelain, hanging) = ((i & 1) > 0, (i & 2) > 0, (i & 4) > 0);
        var reach = (float)(hanging ? Catenary.HangerOffset : Catenary.MastOffset);
        return new LodKind(() => LodModel.Of("surface", level => Cantilever(reach, Contact, Carrier, pushes ? -Stagger : Stagger, pushes, porcelain, hanging, level), 2, still: true,
            45, 150, Graphics.Last(SeesArms)));
    })];

    private static readonly LodKind BeamKind = new(() => LodModel.Of("surface", BeamPiece, 2, still: true, 45, 150, Graphics.Last(SeesMasts)));

    /// <summary>The mast for one place, which it always has.</summary>
    public static LodKind KindFor(Variation thing, MastStyle[] styles)
    {
        var style = styles[thing.Pick(31, [.. styles.Select(s => s.Weight)])];
        return Masts[(Enum.Parse<MastForm>(style.Form, true), style.Rusty)];
    }

    /// <param name="stagger">Metres that the wire is away from the middle of the track, towards the mast.</param>
    public static LodKind ArmFor(Variation thing, double stagger, bool hanging) => Arms[(stagger < 0 ? 1 : 0) + (thing.Value(32) < 0.4 ? 2 : 0) + (hanging ? 4 : 0)];

    /// <summary>Places the pieces of a beam from one end to the other.</summary>
    public static void AddBeam(LodBatch to, Vector3 from, Vector3 until, Vector4 look)
    {
        var length = from.DistanceTo(until);
        var pieces = Math.Max(1, Mathf.RoundToInt(length));
        var along = (until - from) / length;
        var back = along.Cross(Vector3.Up).Normalized();
        var basis = new Basis(along * (length / pieces), back.Cross(along), back);
        for (var i = 0; i < pieces; i++) to.Add(BeamKind, new Transform3D(basis, from + along * (length * (i + 0.5f) / pieces)), look);
    }

    /// <summary>Where the plates with the number are, on both sides of a mast.</summary>
    public static IEnumerable<Transform3D> Plates(LodKind mast)
    {
        var form = Masts.First(m => m.Value == mast).Key.Item1;
        foreach (var side in new[] { 0, Mathf.Pi })
            yield return new Transform3D(new Basis(Vector3.Up, side), Vector3.Zero) * new Transform3D(Basis.Identity, new Vector3(0, PlateHeight, PlateOut(form) + 0.009f));
    }

    private const float PlateHeight = 2.6f;
    private static float PlateOut(MastForm form) => form switch { MastForm.Batten => 0.08f, MastForm.Lattice => 0.29f, MastForm.Beam => 0.112f, _ => 0.2f };

    private static void Insulator(ModelBuilder to, Vector3 from, Vector3 axis, float length, Color colour, bool porcelain, int level)
    {
        to.Use(Mat.Zinc, Fitting, 0.5f);
        var sides = level switch { 0 => 16, 1 => 8, _ => 4 };
        if (level < 2)
        {
            to.Lathe(from, axis, [new(0, 0), new(0.032f, 0), new(0.032f, 0.05f), new(0.022f, 0.06f)], sides);
            to.Lathe(from + axis * (length - 0.06f), axis, [new(0.022f, 0), new(0.034f, 0.01f), new(0.034f, 0.06f), new(0, 0.06f)], sides);
        }
        to.Use(Mat.Ceramic, colour);
        if (level == 2)
        {
            to.Lathe(from, axis, [new(0.04f, 0), new(0.055f, length / 2), new(0.04f, length)], sides);
            return;
        }
        // Sheds that keep the rain apart: thick ones of porcelain, thin ones of silicone.
        var (sheds, wide, core) = porcelain ? (5, 0.075f, 0.033f) : (7, 0.062f, 0.018f);
        List<Vector2> profile = [new(core, 0.055f)];
        for (var i = 0; i < sheds; i++)
        {
            var y = 0.07f + (length - 0.14f) * i / sheds;
            var step = (length - 0.14f) / sheds;
            if (level == 0) profile.AddRange([new(core, y), new(wide * 0.9f, y + step * 0.22f), new(wide, y + step * 0.34f), new(wide * 0.93f, y + step * 0.45f), new(core * 1.15f, y + step * 0.7f)]);
            else profile.AddRange([new(core, y), new(wide, y + step * 0.4f), new(core, y + step * 0.8f)]);
        }
        profile.Add(new(core, length - 0.055f));
        to.Lathe(from, axis, profile, sides);
    }
}
