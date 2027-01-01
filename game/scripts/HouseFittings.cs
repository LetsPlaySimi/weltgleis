using System;
using Godot;
using Weltgleis.Core.Terrain;
using Weltgleis.Game.Models;

namespace Weltgleis.Game;

/// <summary>
/// What makes a house out of a box with a roof: the edge of the roof, gutters, chimneys, dormers, a plinth, balconies, and on a flat roof a
/// parapet and what stands behind it. All sizes are estimates after usual German houses.
/// </summary>
/// <param name="at">A place in the mesh from metres along the house, across it, and the height.</param>
/// <param name="level">Height of the ground.</param>
/// <param name="top">Height of the upper edge of the walls.</param>
/// <param name="eaves">Metres that the roof reaches over the walls.</param>
/// <param name="random">A number from 0 to 1 for each purpose, always the same for this house.</param>
internal sealed class HouseFittings(SceneryMesh.Builder to, Building b, Func<double, double, double, Vector3> at, double level, double top, double eaves,
    Color wall, Color roof, Func<int, double> random)
{
    private static readonly Color Zinc = Skins.With(new(0.46f, 0.48f, 0.5f), Finish.Paint), White = Skins.With(new(0.82f, 0.81f, 0.78f), Finish.Paint),
        Glass = Skins.With(new(0.05f, 0.06f, 0.075f), Finish.Paint), Clinker = Skins.With(new(0.45f, 0.22f, 0.16f), Finish.Brick),
        Concrete = Skins.With(new(0.55f, 0.54f, 0.52f), Finish.Concrete), Dark = Skins.With(new(0.3f, 0.29f, 0.28f), Finish.Concrete);

    private readonly double _halfWidth = b.Width / 2, _halfDepth = b.Depth / 2;

    public void Add(bool balconies)
    {
        var lived = b.Use is BuildingUse.House or BuildingUse.Block;
        if (b.Roof > 0) AddRoofEdges();
        else AddParapet();
        if (!lived) return;
        AddPlinth();
        if (b.Roof > 0)
        {
            AddChimneys();
            AddDormers();
        }
        if (balconies) AddBalconies();
    }

    /// <summary>A box along the axes of the house, without its lower side.</summary>
    private void Box(double u0, double u1, double v0, double v1, double low, double high, Color sides, Color? lid = null)
    {
        to.Quad(at(u0, v1, low), at(u1, v1, low), at(u1, v1, high), at(u0, v1, high), sides);
        to.Quad(at(u1, v0, low), at(u0, v0, low), at(u0, v0, high), at(u1, v0, high), sides);
        to.Quad(at(u1, v1, low), at(u1, v0, low), at(u1, v0, high), at(u1, v1, high), sides);
        to.Quad(at(u0, v0, low), at(u0, v1, low), at(u0, v1, high), at(u0, v0, high), sides);
        to.Quad(at(u0, v1, high), at(u1, v1, high), at(u1, v0, high), at(u0, v0, high), lid ?? sides);
    }

    private double Pitch => b.Roof / Math.Max(_halfDepth, 0.1);

    private double RoofAt(double across) => top + b.Roof - Math.Abs(across) * Pitch;

    private void AddRoofEdges()
    {
        const double thick = 0.2, gutter = 0.13, pipe = 0.05;
        var (u, v) = (_halfWidth + eaves, _halfDepth + eaves);
        var low = RoofAt(v);
        foreach (var side in new[] { -1, 1 })
        {
            // The board at the gable: the roof is not as thin as paper.
            for (var half = -1; half <= 1; half += 2)
            {
                var (a, c) = (at(side * u, half * v, low), at(side * u, 0, top + b.Roof));
                var down = Vector3.Down * (float)thick;
                if (side * half < 0) to.Quad(a + down, c + down, c, a, White);
                else to.Quad(c + down, a + down, a, c, White);
            }
            Box(-u, u, side > 0 ? v - 0.02 : -v - gutter, side > 0 ? v + gutter : -v + 0.02, low - 0.16, low - 0.04, Zinc);
            // From the gutter to the wall and down.
            var (corner, near) = (side * (_halfWidth - 0.25), side * (_halfDepth + pipe + 0.03));
            Box(corner - pipe, corner + pipe, near - pipe, near + pipe, level, low - 0.05, Zinc);
            to.Quad(at(-u, side * v, low - 0.16), at(u, side * v, low - 0.16), at(u, side * _halfDepth, low - 0.16), at(-u, side * _halfDepth, low - 0.16), White);
        }
    }

    private void AddParapet()
    {
        const double thick = 0.25, high = 0.4;
        var (u, v) = (_halfWidth, _halfDepth);
        var edge = b.Use is BuildingUse.Hall or BuildingUse.Shed ? Zinc : wall;
        Box(-u - 0.03, u + 0.03, v - thick, v + 0.03, top - 0.1, top + high, edge, Zinc);
        Box(-u - 0.03, u + 0.03, -v - 0.03, -v + thick, top - 0.1, top + high, edge, Zinc);
        Box(-u - 0.03, -u + thick, -v, v, top - 0.1, top + high, edge, Zinc);
        Box(u - thick, u + 0.03, -v, v, top - 0.1, top + high, edge, Zinc);
        if (b.Width < 7 || b.Depth < 7) return;
        // The head of the stairs or of a lift, and vents.
        if (b.Height > 8) Place(1.6 + random(40), 1.4 + random(41), 2.4, 42, Concrete);
        for (var i = 0; i < 2 + (int)(random(43) * 4); i++) Place(0.35 + 0.5 * random(44 + i), 0.35, 0.7 + random(50 + i), 56 + 2 * i, Zinc);

        void Place(double halfU, double halfV, double height, int purpose, Color colour)
        {
            var (x, y) = ((random(purpose) * 2 - 1) * Math.Max(0, u - halfU - 1), (random(purpose + 1) * 2 - 1) * Math.Max(0, v - halfV - 1));
            Box(x - halfU, x + halfU, y - halfV, y + halfV, top - 0.1, top + height, colour);
        }
    }

    private void AddPlinth()
    {
        const double out_ = 0.05, high = 0.45;
        Box(-_halfWidth - out_, _halfWidth + out_, -_halfDepth - out_, _halfDepth + out_, level - 1, level + high, Dark);
    }

    private void AddChimneys()
    {
        var count = b.Width > 16 ? 2 : 1;
        for (var i = 0; i < count; i++)
        {
            var u = (count == 1 ? random(70) * 1.2 - 0.6 : i * 1.1 - 0.55) * _halfWidth;
            var v = (random(71 + i) * 0.5 - 0.25) * _halfDepth;
            var (half, high) = (0.28 + 0.12 * random(73), top + b.Roof + 0.7 + 0.4 * random(74));
            Box(u - half * 1.3, u + half * 1.3, v - half, v + half, RoofAt(v) - 0.8, high, random(75) > 0.4 ? Clinker : Dark);
            Box(u - half * 1.3 - 0.06, u + half * 1.3 + 0.06, v - half - 0.06, v + half + 0.06, high, high + 0.1, Concrete);
        }
    }

    private void AddDormers()
    {
        if (b.Roof < 2.8 || b.Width < 7 || random(80) < 0.35) return;
        var count = Math.Min(4, (int)(b.Width / 5));
        foreach (var side in new[] { -1, 1 })
        {
            if (random(81 + side) < 0.25) continue;
            for (var i = 0; i < count; i++)
            {
                const double half = 0.8, tall = 1.45;
                var u = ((i + 0.5) / count * 2 - 1) * (_halfWidth - 0.6);
                // The front stands on the roof some way up, and the top runs back until it meets the roof.
                var front = _halfDepth * 0.72;
                var foot = RoofAt(front);
                var back = Math.Max(0, front - tall / Math.Max(Pitch, 0.2));
                if (front - back > front * 0.95) continue;
                var (v0, v1) = side > 0 ? (back, front) : (-front, -back);
                Box(u - half, u + half, v0, v1, foot - 0.1, foot + tall, wall, roof);
                Box(u - half - 0.12, u + half + 0.12, side > 0 ? v0 : v0 - 0.15, side > 0 ? v1 + 0.15 : v1, foot + tall, foot + tall + 0.12, Zinc, roof);
                var (near, far) = (side * (front + 0.03), side * (front + 0.045));
                Pane(u, 0.6, foot + 0.3, foot + tall - 0.15, near, side, White);
                Pane(u - 0.28, 0.24, foot + 0.38, foot + tall - 0.23, far, side, Glass);
                Pane(u + 0.28, 0.24, foot + 0.38, foot + tall - 0.23, far, side, Glass);
            }
        }
    }

    private void Pane(double u, double half, double low, double high, double v, int side, Color colour)
    {
        var (a, c) = side > 0 ? (u - half, u + half) : (u + half, u - half);
        to.Quad(at(a, v, low), at(c, v, low), at(c, v, high), at(a, v, high), colour);
    }

    private void AddBalconies()
    {
        if (b.Height < 8 || b.Width < 9 || random(90) < 0.45) return;
        const double deep = 1.3, half = 1.5, rail = 1.0;
        var floors = (int)(b.Height / 2.6);
        var storey = b.Height / floors;
        var side = random(91) < 0.5 ? -1 : 1;
        var columns = Math.Max(1, (int)(b.Width / 7.5));
        for (var i = 0; i < columns; i++)
            for (var floor = 1; floor < floors; floor++)
            {
                var (u, y) = (((i + 0.5) / columns * 2 - 1) * (_halfWidth - 0.5), level + floor * storey);
                var (v0, v1) = side > 0 ? (_halfDepth, _halfDepth + deep) : (-_halfDepth - deep, -_halfDepth);
                Box(u - half, u + half, v0, v1, y - 0.08, y + 0.1, Concrete);
                to.Quad(at(u - half, v0, y - 0.08), at(u + half, v0, y - 0.08), at(u + half, v1, y - 0.08), at(u - half, v1, y - 0.08), Concrete);
                var outside = side > 0 ? v1 : v0;
                Box(u - half, u + half, outside - 0.03, outside + 0.03, y + 0.1, y + rail, White);
                Box(u - half - 0.03, u - half + 0.03, v0, v1, y + 0.1, y + rail, White);
                Box(u + half - 0.03, u + half + 0.03, v0, v1, y + 0.1, y + rail, White);
            }
    }
}
