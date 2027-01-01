using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Weltgleis.Core.Looks;
using Weltgleis.Core.Network;
using Weltgleis.Core.Track;

namespace Weltgleis.Game.Models;

/// <summary>
/// Rails, sleepers and ballast. The rails are 60E2 and the concrete sleepers B 70, see docs/models.md. All heights are measured
/// from the top of the rails.
/// </summary>
internal static class TrackModel
{
    public const float SleeperSpacing = 0.6f;
    private const float RailAxis = 0.7535f;       // m from the middle of the track to that of a rail
    private const float RailHeight = 0.172f, Pad = 0.006f, SeatHeight = 0.214f;
    private const float SleeperBottom = -RailHeight - Pad - SeatHeight;
    private const float BedTop = -0.225f, Toe = 3, ToeHeight = -1;  // m, the terrain expects the toe there
    internal const float SeesTrack = 4000, FarRail = 160;
    private const float NearRail = 45;
    internal const float SeesSleepers = 550;

    private static readonly Color ConcreteTint = new(0.6f, 0.575f, 0.53f), WoodTint = new(0.31f, 0.265f, 0.225f), RustTint = new(0.3f, 0.22f, 0.175f),
        Steel = new(0.78f, 0.78f, 0.79f), Plate = new(0.13f, 0.12f, 0.12f), Clip = new(0.25f, 0.18f, 0.14f);

    // ---- Rails

    /// <summary>Right half of the 60E2 outline from the foot up to the middle of the head, in metres (EN 13674-1, slightly simplified).</summary>
    private static readonly Vector2[] HalfRail =
    [
        new(0.075f, -0.172f), new(0.075f, -0.1605f), new(0.045f, -0.151f), new(0.02f, -0.1405f), new(0.0105f, -0.127f), new(0.00825f, -0.1f),
        new(0.0095f, -0.066f), new(0.0135f, -0.054f), new(0.0225f, -0.047f), new(0.0362f, -0.0415f), new(0.0368f, -0.036f), new(0.036f, -0.0143f),
        new(0.0335f, -0.0068f), new(0.0265f, -0.0021f), new(0.0135f, -0.0004f),
    ];

    private static readonly Vector2[] SimpleRail =
        [new(0.075f, -0.172f), new(0.075f, -0.16f), new(0.01f, -0.135f), new(0.0095f, -0.055f), new(0.0365f, -0.04f), new(0.036f, -0.012f), new(0.0265f, -0.0021f)];

    /// <summary>The outline of a whole rail, tilted 1 in 40 towards the middle of the track.</summary>
    private static Vector2[] RailOutline(Vector2[] half, float side) =>
        [.. half.Concat(half.Reverse().Select(p => p with { X = -p.X })).Select(p => new Vector2(p.X - side * p.Y / 40 * -1, p.Y))];

    // ---- Sleepers

    /// <summary>The cross-section of a B 70 at a distance from its end. All in metres.</summary>
    private readonly record struct Section(float Along, float Top, float TopWidth, float Shoulder, float ShoulderWidth, float BottomWidth);

    // From the drawing of the B 70 W 14. The humps beside the seat hold the guide plates.
    private static readonly Section[] Sections =
    [
        new(0.004f, 0.196f, 0.160f, 0.120f, 0.236f, 0.284f), new(0.017f, 0.210f, 0.171f, 0.135f, 0.246f, 0.300f), new(0.284f, 0.211f, 0.171f, 0.135f, 0.246f, 0.300f),
        new(0.330f, 0.216f, 0.166f, 0.138f, 0.245f, 0.300f), new(0.362f, 0.233f, 0.160f, 0.140f, 0.244f, 0.300f), new(0.384f, 0.233f, 0.160f, 0.140f, 0.244f, 0.300f),
        new(0.400f, 0.2215f, 0.160f, 0.140f, 0.244f, 0.300f), new(0.696f, 0.2066f, 0.160f, 0.140f, 0.244f, 0.300f), new(0.712f, 0.219f, 0.160f, 0.140f, 0.244f, 0.300f),
        new(0.735f, 0.219f, 0.161f, 0.140f, 0.243f, 0.299f), new(0.800f, 0.198f, 0.171f, 0.138f, 0.243f, 0.295f), new(1.100f, 0.175f, 0.150f, 0.120f, 0.172f, 0.220f),
        new(1.300f, 0.175f, 0.150f, 0.120f, 0.172f, 0.220f),
    ];

    public static ModelBuilder.Shape ConcreteSleeper(int level)
    {
        var to = new ModelBuilder { Rail = 0 };
        to.Use(Mat.Concrete, ConcreteTint, open: 0.95f);
        if (level >= 2) to.Box(new Vector3(0, SleeperBottom + 0.11f, 0), new Vector3(2.6f, 0.19f, 0.18f));
        else
        {
            var half = level == 0 ? Sections : [Sections[1], Sections[2], Sections[5], Sections[6], Sections[7], Sections[10], Sections[11], Sections[12]];
            var all = half.Select(s => (X: s.Along - 1.3f, S: s)).Concat(half.Reverse().Skip(1).Select(s => (X: 1.3f - s.Along, S: s))).ToList();
            Loft(to, all, level == 0 ? 0.008f : 0);
            Cap(to, all[0], -1);
            Cap(to, all[^1], 1);
        }
        if (level < 2) Fastenings(to, level, wood: false);
        return to.ToShape();
    }

    /// <summary>The sides and the top of a sleeper, from section to section.</summary>
    /// <param name="round">Metres that are taken off the edges.</param>
    private static void Loft(ModelBuilder to, List<(float X, Section S)> all, float round)
    {
        // From the bottom at the back over the top to the bottom at the front: position and whether the paint of time comes off here.
        List<(Vector2 At, float Edge)> Around(Section s)
        {
            List<(Vector2, float)> right = [(new(s.BottomWidth / 2, 0), 0), (new(s.ShoulderWidth / 2, s.Shoulder), 0)];
            var (shoulder, corner) = (new Vector2(s.ShoulderWidth / 2, s.Shoulder), new Vector2(s.TopWidth / 2, s.Top));
            if (round > 0)
            {
                right.Add((corner + (shoulder - corner).Normalized() * round, 0));
                right.Add((corner + new Vector2(-round * 0.35f, -round * 0.35f), 1));
                right.Add((corner + new Vector2(-round, 0), 0));
            }
            else right.Add((corner, 0));
            return [.. right, .. Enumerable.Reverse(right).Select(p => (p.Item1 with { X = -p.Item1.X }, p.Item2))];
        }

        var rings = all.Select(a => Around(a.S)).ToList();
        var n = rings[0].Count;
        for (var k = 0; k + 1 < n; k++)
        {
            // Every strip has corners of its own, with normals that are smooth along the sleeper and, on the roundings, across it.
            var ids = new int[all.Count, 2];
            for (var i = 0; i < all.Count; i++)
                for (var j = 0; j < 2; j++)
                {
                    Vector2 Out(int strip) => Perpendicular(rings[i][strip + 1].At - rings[i][strip].At);
                    var normal = Out(k);
                    if (round > 0 && rings[i][k + j].Edge > 0) normal = (Out(k) + Out(j == 0 ? k - 1 : k + 1)).Normalized();
                    var (p, edge) = rings[i][k + j];
                    var (before, after) = (Math.Max(i - 1, 0), Math.Min(i + 1, all.Count - 1));
                    var slope = (rings[after][k + j].At.Y - rings[before][k + j].At.Y) / Math.Max(all[after].X - all[before].X, 1e-4f);
                    ids[i, j] = to.Vertex(new Vector3(all[i].X, SleeperBottom + p.Y, p.X), new Vector3(-slope * normal.Y, normal.Y, normal.X),
                        new Vector2(all[i].X, k * 0.1f + p.X), edge);
                }
            for (var i = 0; i + 1 < all.Count; i++) to.Quad(ids[i, 0], ids[i + 1, 0], ids[i + 1, 1], ids[i, 1]);
        }
    }

    private static Vector2 Perpendicular(Vector2 d) => new Vector2(d.Y, -d.X).Normalized();

    private static void Cap(ModelBuilder to, (float X, Section S) end, float side)
    {
        var s = end.S;
        Vector2[] ring = [new(s.BottomWidth / 2, 0), new(s.ShoulderWidth / 2, s.Shoulder), new(s.TopWidth / 2, s.Top), new(-s.TopWidth / 2, s.Top), new(-s.ShoulderWidth / 2, s.Shoulder), new(-s.BottomWidth / 2, 0)];
        var first = ring.Select(p => to.Vertex(new Vector3(end.X, SleeperBottom + p.Y, p.X), new Vector3(side, 0, 0), p)).ToArray();
        for (var i = 1; i + 1 < ring.Length; i++) to.Triangle(first[0], first[i], first[i + 1]);
    }

    /// <summary>Beech or oak, 2.6 m x 0.26 m x 0.16 m, with ribbed plates.</summary>
    public static ModelBuilder.Shape WoodenSleeper(int level)
    {
        var to = new ModelBuilder();
        const float top = -RailHeight - 0.024f, height = 0.16f;
        to.Use(Mat.Wood, WoodTint, open: 0.95f);
        to.Box(new Vector3(0, top - height / 2, 0), new Vector3(2.6f, height, 0.26f), level == 0 ? 0.012f : 0);
        if (level < 2) Fastenings(to, level, wood: true);
        return to.ToShape();
    }

    /// <summary>What holds the rails: tension clamps with guide plates on concrete, ribbed plates with clamps and screws on wood.</summary>
    private static void Fastenings(ModelBuilder to, int level, bool wood)
    {
        foreach (var rail in new[] { -RailAxis, RailAxis })
        {
            // On wood the plate lies on the sleeper, on concrete the pad does.
            if (wood)
            {
                to.Use(Mat.Rust, Clip, 0.4f);
                to.Box(new Vector3(rail, -RailHeight - 0.014f, 0), new Vector3(0.345f, 0.018f, 0.16f), level == 0 ? 0.003f : 0);
            }
            foreach (var side in new[] { -1f, 1f })
            {
                var x = rail + side * 0.115f;
                var foot = -RailHeight + 0.012f; // the top of the foot of the rail at its edge
                if (level > 0)
                {
                    to.Use(Mat.Rust, Clip, 0.3f);
                    to.Box(new Vector3(x, foot + 0.008f, 0), new Vector3(0.09f, 0.035f, 0.13f));
                    continue;
                }
                if (!wood)
                {
                    // Guide plate of black plastic, against the hump of the sleeper.
                    to.Use(Mat.Rubber, Plate);
                    to.Box(new Vector3(rail + side * 0.118f, -RailHeight + 0.002f, 0), new Vector3(0.075f, 0.022f, 0.145f), 0.004f);
                }
                else
                {
                    to.Use(Mat.Rust, Clip, 0.4f);
                    to.Box(new Vector3(rail + side * 0.088f, -RailHeight + 0.008f, 0), new Vector3(0.018f, 0.03f, 0.13f), 0.004f);
                }
                // The clamp is a bent rod: a loop in the middle around the screw, two arms that press on the foot of the rail.
                to.Use(Mat.Rust, Clip, 0.2f);
                foreach (var z in new[] { -1f, 1f })
                {
                    Vector3 P(float dx, float dy, float dz) => new(x + side * dx, foot + dy, z * dz);
                    to.Tube([P(-0.028f, 0.014f, 0.016f), P(0.004f, 0.016f, 0.018f), P(0.03f, 0.013f, 0.024f), P(0.043f, 0.008f, 0.04f), P(0.036f, 0.012f, 0.057f),
                        P(0.01f, 0.026f, 0.062f), P(-0.022f, 0.024f, 0.06f), P(-0.045f, 0.009f, 0.054f), P(-0.05f, 0.007f, 0.044f)], 0.0068f, 6);
                }
                to.Tube([new(x - side * 0.03f, foot + 0.014f, -0.017f), new(x - side * 0.036f, foot + 0.014f, 0), new(x - side * 0.03f, foot + 0.014f, 0.017f)], 0.0068f, 6);
                // Washer and the head of the screw.
                to.Lathe(new Vector3(x, foot + 0.02f, 0), Vector3.Up, [new(0.022f, 0), new(0.022f, 0.005f), new(0.017f, 0.007f)], 10);
                to.Bar(Outline2D.Of([.. Enumerable.Range(0, 6).Select(i => Vector2.FromAngle(Mathf.Tau * i / 6) * 0.0185f)]), new Vector3(x, foot + 0.026f, 0), new Vector3(x, foot + 0.05f, 0), Vector3.Forward, 0.003f);
            }
        }
    }

    // ---- Loose stones on the bed, for the last metres in front of the eye

    private const int StonesAlong = 1;
    public const int StonePatches = 6;

    /// <summary>The stones around one sleeper. Another number is another heap. Further away every third is enough.</summary>
    public static ModelBuilder.Shape Stones(int patch, int level)
    {
        // The seed is fixed: every start makes the same heaps.
        var random = new Random(4711 + patch);
        float Next(float low, float high) => low + (float)random.NextDouble() * (high - low);
        var to = new ModelBuilder();
        for (var i = 0; i < (Graphics.Current.HasDeepBallast ? 1100 : 420) * StonesAlong; i++)
        {
            var x = Next(-2.5f, 2.5f);
            var z = Next(-SleeperSpacing / 2, SleeperSpacing / 2);
            // Few lie on the sleepers, most in the bays and on the shoulders.
            var onSleeper = Math.Abs(z) < 0.12f && Math.Abs(x) < 1.32f;
            if (onSleeper && random.NextDouble() < 0.97) continue;
            if (Math.Abs(Math.Abs(x) - RailAxis) < 0.09f) continue;
            if (level > 0 && i % 3 != 0) continue;
            var size = Next(0.016f, 0.031f); // half of 32 to 63 mm
            var y = BedHeight(x) + size * (Graphics.Current.HasDeepBallast ? Next(-0.35f, 0.6f) : Next(-0.6f, 0.3f)) + (onSleeper ? 0.05f : 0);
            var grey = Next(0.42f, 0.66f);
            var warm = Next(0, 0.05f) + 0.1f * Mathf.Exp(-Mathf.Pow((Math.Abs(x) - RailAxis) / 0.35f, 2));
            to.Use(Mat.Stone, new Color(grey + warm, grey + warm * 0.25f, grey - warm * 0.4f), open: Next(0.75f, 1));
            Stone(to, new Vector3(x, y, z), size * (level > 0 ? 1.25f : 1), random, simple: level > 0);
        }
        return to.ToShape();
    }

    /// <summary>A broken stone: a box with random corners cut off, which gives the flat faces of crushed rock.</summary>
    private static void Stone(ModelBuilder to, Vector3 at, float size, Random random, bool simple)
    {
        float Next(float low, float high) => low + (float)random.NextDouble() * (high - low);
        var turn = Basis.FromEuler(new Vector3(Next(0, 6.3f), Next(0, 6.3f), Next(0, 6.3f)));
        var stretch = new Vector3(Next(0.8f, 1.25f), Next(0.6f, 0.95f), Next(0.7f, 1.1f)) * size;
        if (simple)
        {
            // Only the upper half of a block with four sides.
            Vector3[] foot = [new(-1, -0.5f, -0.9f), new(1.1f, -0.4f, -0.8f), new(0.9f, -0.5f, 1), new(-0.9f, -0.4f, 0.9f)];
            var tip = new Vector3(Next(-0.5f, 0.5f), Next(0.6f, 1), Next(-0.5f, 0.5f));
            var around = Basis.FromEuler(new Vector3(Next(-0.3f, 0.3f), Next(0, 6.3f), Next(-0.3f, 0.3f)));
            for (var i = 0; i < 4; i++)
            {
                var (a, b, c) = (around * (foot[i] * stretch), around * (foot[(i + 1) % 4] * stretch), around * (tip * stretch));
                var normal = (c - a).Cross(b - a).Normalized();
                if (normal.Y < 0) normal = -normal;
                to.Triangle(to.Vertex(at + a, normal, new(at.X + a.X, at.Z + a.Z)), to.Vertex(at + b, normal, new(at.X + b.X, at.Z + b.Z)), to.Vertex(at + c, normal, new(at.X + c.X, at.Z + c.Z)));
            }
            return;
        }
        // The corners of an icosahedron, moved about.
        var g = 1.618f;
        Vector3[] corners = [new(-1, g, 0), new(1, g, 0), new(-1, -g, 0), new(1, -g, 0), new(0, -1, g), new(0, 1, g), new(0, -1, -g), new(0, 1, -g), new(g, 0, -1), new(g, 0, 1), new(-g, 0, -1), new(-g, 0, 1)];
        for (var i = 0; i < 12; i++) corners[i] = turn * (corners[i].Normalized() * Next(0.72f, 1.18f) * stretch);
        int[] faces = [0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11, 1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8, 3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9, 4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1];
        for (var i = 0; i < faces.Length; i += 3)
        {
            var (a, b, c) = (corners[faces[i]], corners[faces[i + 1]], corners[faces[i + 2]]);
            var normal = (b - a).Cross(c - a).Normalized();
            if (normal.Dot(a + b + c) < 0) normal = -normal;
            if (normal.Y < -0.6f) continue; // nobody sees it from below
            var flat = Math.Abs(normal.Y) > 0.6f ? new Vector2(1, 0) : new Vector2(0, 1);
            Vector2 Uv(Vector3 p) => flat.X > 0 ? new(at.X + p.X, at.Z + p.Z) : new(at.X + p.X + p.Z, p.Y);
            to.Triangle(to.Vertex(at + a, normal, Uv(a)), to.Vertex(at + b, normal, Uv(b)), to.Vertex(at + c, normal, Uv(c)));
        }
    }

    private const float Shoulder = 1.75f;

    /// <summary>Height of the bed at a distance from the middle of the track, without its bumps.</summary>
    /// <param name="half">Metres to the middle between this track and the next one on that side. In between the ballast is level.</param>
    private static float BedHeight(float x, float half = float.PositiveInfinity)
    {
        x = Math.Abs(x);
        if (x < Shoulder) return BedTop + 0.025f * Mathf.SmoothStep(1.1f, 1.5f, x);
        return half <= Stretch.Shared ? BedTop + 0.025f - 0.09f * Mathf.SmoothStep(Shoulder, Math.Max(half, Shoulder + 0.1f), x)
            : Mathf.Lerp(BedTop + 0.025f, ToeHeight, (x - Shoulder) / (Toe - Shoulder));
    }

    // ---- What follows the course of the line

    /// <summary>About a hundred metres of track.</summary>
    public sealed class Stretch
    {
        /// <summary>Half the distance to the next track up to which both share one level bed (estimate).</summary>
        public const float Shared = 3.3f;

        public required TrackPose[] Poses { get; init; }
        /// <summary>For each pose the metres to the middle between this track and the next one, on the left and on the right.</summary>
        public required (float Left, float Right)[] Halves { get; init; }
        /// <summary>Metres from the first pose to the first sleeper.</summary>
        public required float FirstSleeper { get; init; }
        public required bool Wood { get; init; }

        public TrackPose Middle => Poses[Poses.Length / 2];
        public Vector3 Centre => new((float)Middle.X, (float)Middle.Y, (float)Middle.Z);

        /// <summary>The poses around the middle, where the numbers are small.</summary>
        public Transform3D[] Places() => [.. Poses.Select(p => Draw.ToTransform(p with { X = p.X - Middle.X, Y = p.Y - Middle.Y, Z = p.Z - Middle.Z }))];
    }

    private const int StepsPerStretch = 20; // of 5 m

    /// <summary>Cuts all tracks of a network into stretches. Takes a moment; meant for the background.</summary>
    /// <param name="poses">The places along a chain of points.</param>
    public static List<Stretch> Lay(TrackGraph graph, Func<TrackGraph, List<int>, List<TrackPose>> poses, GeoFrame frame, SleeperStyle style)
    {
        var spacing = new TrackSpacing(graph);
        return [.. graph.Chains().ToList().AsParallel().AsOrdered().SelectMany(chain =>
        {
            var course = poses(graph, chain);
            var halves = spacing.Along(chain, 2 * Stretch.Shared).Select(s => ((float)s.Left / 2, (float)s.Right / 2)).ToArray();

            var stretches = new List<Stretch>();
            var next = 0.0;
            for (var first = 0; first + 1 < course.Count; first += StepsPerStretch)
            {
                var count = Math.Min(StepsPerStretch + 1, course.Count - first);
                var part = course.GetRange(first, count).ToArray();
                var length = 0.0;
                for (var i = 1; i < count; i++) length += Math.Sqrt(Math.Pow(part[i].X - part[i - 1].X, 2) + Math.Pow(part[i].Y - part[i - 1].Y, 2) + Math.Pow(part[i].Z - part[i - 1].Z, 2));
                var way = graph.Way(chain[first + count / 2 - 1], chain[first + count / 2]);
                var middle = part[count / 2];
                // Old sleepers are left in long pieces and not one by one. The way on the map keeps its number on every route.
                var wood = Variation.Of(way.Id).Value(65) < (way.Service ? style.WoodOnSidings : style.WoodOnMainTracks);
                stretches.Add(new() { Poses = part, Halves = halves[first..(first + count)], FirstSleeper = (float)next, Wood = wood });
                // Where the next sleeper is after the end of this piece.
                var after = Math.Ceiling((length - next) / SleeperSpacing - 1e-6) * SleeperSpacing + next;
                next = Math.Max(0, after - length);
            }
            return stretches;
        })];
    }

    private static float[] Along(Transform3D[] places)
    {
        var along = new float[places.Length];
        for (var i = 1; i < along.Length; i++) along[i] = along[i - 1] + places[i].Origin.DistanceTo(places[i - 1].Origin);
        return along;
    }

    /// <summary>What is seen from far away: the bed without stones and the simplest rails.</summary>
    public static (ModelBuilder.Shape Bed, ModelBuilder.Shape Rails) Coarse(Stretch stretch, GeoFrame frame)
    {
        var places = stretch.Places();
        var along = Along(places);
        return (Bed(stretch, places, along, frame, fine: false), Rails(places, along, null));
    }

    /// <summary>What is seen from close by. The finer rails can be left out.</summary>
    public static (ModelBuilder.Shape Bed, ModelBuilder.Shape? Fine, ModelBuilder.Shape Simple) Near(Stretch stretch, GeoFrame frame, bool finest)
    {
        var places = stretch.Places();
        var along = Along(places);
        return (Bed(stretch, places, along, frame, fine: true), finest ? Rails(places, along, HalfRail) : null, Rails(places, along, SimpleRail));
    }

    /// <param name="half">The outline, or null for the simplest rail: only its top and its sides.</param>
    private static ModelBuilder.Shape Rails(Transform3D[] places, float[] along, Vector2[]? half)
    {
        var to = new ModelBuilder();
        foreach (var side in new[] { -1f, 1f })
        {
            var outline = half is null ? [new(0.075f, -0.172f), new(0.036f, -0.03f), new(0.033f, -0.001f), new(-0.033f, -0.001f), new(-0.036f, -0.03f), new(-0.075f, -0.172f)] : RailOutline(half, side);
            var round = 0f;
            for (var k = 0; k + 1 < outline.Length; k++)
            {
                var (a, b) = (outline[k], outline[k + 1]);
                // Wheels keep a band on the top bright, a little further inside than the middle, and the corner towards the track.
                var middle = (a + b) / 2;
                var worn = middle.Y > -0.004f || middle.Y > -0.012f && middle.X * side < 0;
                if (worn) to.Use(Mat.Polished, Steel);
                else to.Use(Mat.Rust, RustTint, 0.2f, middle.Y < -0.045f ? 0.75f : 1);
                Vector2 Out(int i) => Perpendicular(outline[Math.Clamp(i + 1, 1, outline.Length - 1)] - outline[Math.Clamp(i, 0, outline.Length - 2)]);
                // Smooth where the outline is round, hard at the edges of the foot.
                Vector2 Normal(int corner) => Out(corner - 1).Dot(Out(corner)) > 0.6f && half is not null ? (Out(corner - 1) + Out(corner)).Normalized() : Out(k);
                var (na, nb) = (Normal(k), Normal(k + 1));
                var width = a.DistanceTo(b);
                var last = (-1, -1);
                for (var i = 0; i < places.Length; i++)
                {
                    Vector3 At(Vector2 p) => places[i] * new Vector3(side * RailAxis + p.X, p.Y, 0);
                    Vector3 Turn(Vector2 n) => places[i].Basis * new Vector3(n.X, n.Y, 0);
                    var now = (to.Vertex(At(a), Turn(na), new(round, along[i])), to.Vertex(At(b), Turn(nb), new(round + width, along[i])));
                    to.Height(now.Item1, a.Y);
                    to.Height(now.Item2, b.Y);
                    if (i > 0) to.Quad(last.Item1, last.Item2, now.Item2, now.Item1);
                    last = now;
                }
                round += width;
            }
        }
        return to.ToShape();
    }

    private static readonly float[] Across = [-3.12f, -2.75f, -2.3f, -1.95f, -1.75f, -1.5f, -1.2f, -0.95f, -0.75f, -0.5f, 0, 0.5f, 0.75f, 0.95f, 1.2f, 1.5f, 1.75f, 1.95f, 2.3f, 2.75f, 3.12f];
    private static readonly float[] CoarseAcross = [-3.12f, -1.75f, -1.3f, 0, 1.3f, 1.75f, 3.12f];

    private static ModelBuilder.Shape Bed(Stretch stretch, Transform3D[] places, float[] along, GeoFrame frame, bool fine)
    {
        var poses = stretch.Poses;
        var across = fine ? Across : CoarseAcross;
        // Finer than the track, or the edge would be a straight line.
        var step = fine ? 0.85f : 5;
        var rows = (int)Math.Ceiling(along[^1] / step) + 1;
        var (vertices, normals, uvs, uvs2, colours, indices) = (new List<Vector3>(), new List<Vector3>(), new List<Vector2>(), new List<Vector2>(), new List<Color>(), new List<int>());
        var origin = frame.Surface(new(poses[0].X, poses[0].Z));
        var (baseEast, baseNorth) = (SurfaceGrid.WholePeriods(origin.East), SurfaceGrid.WholePeriods(origin.North));
        for (var row = 0; row < rows; row++)
        {
            var s = Math.Min(row * step, along[^1]);
            var i = Math.Clamp(Array.FindIndex(along, a => a >= s), 1, along.Length - 1);
            var t = (s - along[i - 1]) / Math.Max(along[i] - along[i - 1], 1e-6f);
            var place = places[i - 1].InterpolateWith(places[i], t);
            double Mix(Func<TrackPose, double> of) => of(poses[i - 1]) + (of(poses[i]) - of(poses[i - 1])) * t;
            float Half(bool right)
            {
                var (a, b) = (right ? stretch.Halves[i - 1].Right : stretch.Halves[i - 1].Left, right ? stretch.Halves[i].Right : stretch.Halves[i].Left);
                return float.IsFinite(a) && float.IsFinite(b) ? Mathf.Lerp(a, b, t) : float.PositiveInfinity;
            }
            var (left, right) = (Half(false), Half(true));
            var (worldX, worldZ) = (Mix(p => p.X), Mix(p => p.Z));
            var state = frame.AlongLine(new(worldX, worldZ));
            for (var k = 0; k < across.Length; k++)
            {
                var x = across[k];
                var half = x < 0 ? left : right;
                var shared = half <= Stretch.Shared;
                // Up to the middle between two tracks, a little over it so that no gap is left.
                if (shared) x = Math.Sign(x) * Math.Min(Math.Abs(x) <= 1.5f ? Math.Abs(x) : Mathf.Remap(Math.Abs(x), 1.5f, 3.12f, 1.5f, Math.Max(1.5f, half)), half) * 1.008f;
                (double East, double North) SurfaceAt(float offset)
                {
                    var from = place * new Vector3(offset, 0, 0) - place.Origin;
                    return frame.Surface(new(worldX + from.X, worldZ + from.Z));
                }
                var y = BedHeight(x, half);
                if (fine)
                {
                    // The seams between two pieces have to match, so the bumps come from the place and not from a counter.
                    var surface = SurfaceAt(x);
                    var slope = shared ? 0.35f * Mathf.SmoothStep(1.5f, 2.2f, Math.Abs(x)) : Mathf.SmoothStep(1.5f, 2.2f, Math.Abs(x));
                    double Bump(double size, int purpose) => 2 * Lattice(surface.East / size, surface.North / size, purpose) - 1;
                    y += (float)(0.02 * Bump(0.8, 1) + slope * 0.045 * Bump(1.7, 2));
                    if (!shared) x += (float)(slope * (0.08 * Bump(2.3, 3) + 0.07 * Bump(0.9, 4)));
                }
                // After the corner has been moved, or the stones would be stretched.
                var on = SurfaceAt(x);
                vertices.Add(place * new Vector3(x, y, 0));
                uvs.Add(new((float)(on.East - baseEast), (float)(on.North - baseNorth)));
                // Between two tracks there is no edge where grass grows and single stones lie.
                uvs2.Add(new(shared && Math.Abs(x) > Shoulder ? Math.Sign(x) * (Shoulder + 0.25f * (Math.Abs(x) - Shoulder)) : x, y));
                colours.Add(new((float)state.Dirt, (float)state.Decay, 0));
                normals.Add(Vector3.Zero);
            }
            if (row == 0) continue;
            for (var k = 0; k + 1 < across.Length; k++)
            {
                var a = (row - 1) * across.Length + k;
                var c = row * across.Length + k;
                indices.AddRange([a, c, a + 1, a + 1, c, c + 1]);
            }
        }
        for (var i = 0; i < indices.Count; i += 3)
        {
            var (a, b, c) = (indices[i], indices[i + 1], indices[i + 2]);
            var normal = (vertices[c] - vertices[a]).Cross(vertices[b] - vertices[a]);
            foreach (var v in new[] { a, b, c }) normals[v] += normal;
        }
        return new([.. vertices], [.. normals.Select(n => n.Normalized())], [.. uvs], [.. uvs2], [.. colours], new byte[vertices.Count * 4], [.. indices]);
    }

    /// <summary>Smooth noise from 0 to 1 on a plane.</summary>
    private static double Lattice(double x, double y, int purpose)
    {
        var (i, j) = (Math.Floor(x), Math.Floor(y));
        var (u, v) = (x - i, y - j);
        (u, v) = (u * u * (3 - 2 * u), v * v * (3 - 2 * v));
        double At(double a, double b) => Core.Terrain.Planting.Random((int)a, (int)b, purpose);
        return (At(i, j) * (1 - u) + At(i + 1, j) * u) * (1 - v) + (At(i, j + 1) * (1 - u) + At(i + 1, j + 1) * u) * v;
    }

    // ---- For the main thread

    /// <summary>The bed and the rails that are always there. The bed is hidden while a finer one is shown.</summary>
    public static MeshInstance3D ShowCoarse(Node3D parent, Vector3 centre, ModelBuilder.Shape bed, ModelBuilder.Shape rails)
    {
        parent.AddChild(RailNode(centre, rails, FarRail, SeesTrack * LodField.Coarseness));
        var node = new MeshInstance3D { Mesh = bed.ToMesh(Materials.Of("ballast")), Position = centre, VisibilityRangeEnd = SeesTrack, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        parent.AddChild(node);
        return node;
    }

    public static Node3D ShowNear(Node3D parent, Vector3 centre, (ModelBuilder.Shape Bed, ModelBuilder.Shape? Fine, ModelBuilder.Shape Simple) near)
    {
        var node = new Node3D();
        parent.AddChild(node);
        node.AddChild(new MeshInstance3D { Mesh = near.Bed.ToMesh(Materials.Of("ballast")), Position = centre, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        if (near.Fine is { } fine) node.AddChild(RailNode(centre, fine, 0, NearRail));
        node.AddChild(RailNode(centre, near.Simple, near.Fine is null ? 0 : NearRail, FarRail));
        return node;
    }

    private static MeshInstance3D RailNode(Vector3 centre, ModelBuilder.Shape shape, float near, float far)
    {
        var rail = new MeshInstance3D
        {
            Mesh = shape.ToMesh(Materials.Of("surface_long", near, far)),
            Position = centre,
            VisibilityRangeEnd = far / LodField.Coarseness + 80,
            CastShadow = far <= FarRail ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
        };
        rail.SetInstanceShaderParameter("look", new Vector4(0.3f, 0.35f, 0.4f, 0.5f));
        return rail;
    }

    // ---- Things that repeat

    /// <summary>How many levels of sleepers and stones throw a shadow.</summary>
    private static int Shadows => Graphics.Current.HasTrackShadows ? 1 : 0;

    private static readonly LodKind Concrete = new(() => LodModel.Of("surface", ConcreteSleeper, Shadows, still: true, 20, 100, Graphics.Last(SeesSleepers)));
    private static readonly LodKind Wood = new(() => LodModel.Of("surface", WoodenSleeper, Shadows, still: true, 20, 100, Graphics.Last(SeesSleepers)));
    // With the lowest level of detail there are none.
    private static readonly LodKind[] Heaps = [.. Enumerable.Range(0, StonePatches).Select(p =>
        new LodKind(() => Graphics.SkipsFinest ? new LodModel() : LodModel.Of("surface", l => Stones(p, l),
            // In a deep bed the stones already shade each other without.
            Graphics.Current.HasDeepBallast ? 0 : Shadows,
            // Each sleeper has hundreds of them, so finer models do not mean that they are seen from further away.
            [.. (Graphics.Current.HasDeepBallast ? new[] { 7f, 20 } : [17]).Select(Graphics.Last)])))];

    /// <summary>The sleepers of a stretch and the loose stones around them.</summary>
    public static LodBatch Sleepers(Stretch stretch, GeoFrame frame)
    {
        var (middle, places) = (stretch.Middle, stretch.Places());
        var batch = new LodBatch(middle.X, middle.Z);
        var around = frame.AlongLine(new(middle.X, middle.Z));
        var next = stretch.FirstSleeper;
        for (var i = 0; i + 1 < places.Length; i++)
        {
            var (from, to) = (places[i], places[i + 1]);
            var length = from.Origin.DistanceTo(to.Origin);
            for (; next < length; next += SleeperSpacing)
            {
                var place = new Transform3D(from.Basis.Slerp(to.Basis, next / length), from.Origin.Lerp(to.Origin, next / length));
                var thing = frame.At(new(middle.X + place.Origin.X, middle.Z + place.Origin.Z));
                place.Origin.Y += (float)middle.Y;
                var look = LodBatch.ToLook(Condition.Of(thing, around));
                // Not laid with a ruler: up to 1 cm along and half a degree askew. Estimates.
                var askew = new Transform3D(new Basis(Vector3.Up, 0.012f * ((float)thing.Value(61) - 0.5f)), new Vector3(0, 0, 0.02f * ((float)thing.Value(62) - 0.5f)));
                batch.Add(stretch.Wood ? Wood : Concrete, place * askew, look);
                // One number for which heap it is and which way around.
                var heap = (int)(thing.Value(63) * 0.999999 * 2 * StonePatches);
                var turned = heap % 2 == 0 ? new Transform3D(new Basis(Vector3.Up, Mathf.Pi), Vector3.Zero) : Transform3D.Identity;
                batch.Add(Heaps[heap / 2], place * turned, look);
            }
            next -= length;
        }
        return batch;
    }
}
