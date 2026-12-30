using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Weltgleis.Core.Network;
using Weltgleis.Core.Terrain;

namespace Weltgleis.Game;

/// <summary>The road over the tracks at level crossings. It belongs to the landscape and never changes.</summary>
public partial class CrossingRoadView : Node3D
{
    internal const float SeenFrom = 2500;
    private const double Step = 1;             // m between the cross sections of the road
    private const double Deck = 2.6;           // m to each side of a track that are level with the rails
    private const double Ramp = 0.07;          // steepest way up to the rails (estimate)
    private const double Sunk = 0.015, OverGround = 0.1, Thickness = 1.5;

    private static readonly StandardMaterial3D Asphalt = Surface(new Color(0.2f, 0.2f, 0.21f));
    private static readonly StandardMaterial3D Gravel = Surface(new Color(0.42f, 0.38f, 0.31f));

    private static StandardMaterial3D Surface(Color colour)
    {
        var material = Draw.Material(colour, 0.95f);
        material.CullMode = BaseMaterial3D.CullModeEnum.Disabled;
        return material;
    }

    public CrossingRoadView(TrackGraph graph, TerrainShaper shaper)
    {
        foreach (var crossing in LevelCrossings.Find(graph)) AddRoad(new CrossingRoad(crossing.Data, graph), shaper);
    }

    private void AddRoad(CrossingRoad road, TerrainShaper shaper)
    {
        var data = road.Data;
        var half = data.Width / 2;
        var sections = new List<(Vector3 Left, Vector3 Right)>();
        var centre = road.At(road.Length / 2);
        for (var i = 0; i <= (int)Math.Ceiling(road.Length / Step); i++)
        {
            var along = Math.Min(i * Step, road.Length);
            var (place, forward) = (road.At(along), road.DirectionAt(along));
            var right = new Point(-forward.Z, forward.X) * half;
            double At(Point side)
            {
                var ground = shaper.Height(place.X + side.X, place.Z + side.Z) + OverGround;
                return Math.Max(ground, road.RailHeight(along) - Sunk - Math.Max(0, road.ToTrack(along) - Deck) * Ramp);
            }
            // Level from side to side, over whatever ground is there.
            var height = road.ToTrack(along) <= Deck ? road.RailHeight(along) - Sunk
                : Math.Max(At(new Point(0, 0)), Math.Max(At(right), At(right * -1)));
            Vector3 Corner(Point side) => new((float)(place.X + side.X - centre.X), (float)height, (float)(place.Z + side.Z - centre.Z));
            sections.Add((Corner(right * -1), Corner(right)));
        }

        var surface = new SurfaceTool();
        surface.Begin(Mesh.PrimitiveType.Triangles);
        surface.SetMaterial(data.Unpaved ? Gravel : Asphalt);
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            surface.SetNormal((c - a).Cross(b - a).Normalized());
            foreach (var vertex in new[] { a, b, c, a, c, d }) surface.AddVertex(vertex);
        }
        var down = Vector3.Down * (float)Thickness;
        foreach (var (from, to) in sections.Zip(sections.Skip(1)))
        {
            Quad(from.Left, to.Left, to.Right, from.Right);
            Quad(from.Left + down, to.Left + down, to.Left, from.Left);
            Quad(from.Right, to.Right, to.Right + down, from.Right + down);
        }
        AddChild(new MeshInstance3D
        {
            Mesh = surface.Commit(),
            Position = new Vector3((float)centre.X, 0, (float)centre.Z),
            VisibilityRangeEnd = SeenFrom,
        });
    }
}

/// <summary>The course of a road over the tracks and where these are on it.</summary>
internal sealed class CrossingRoad
{
    private readonly Point[] _points;
    private readonly double[] _distances;
    private readonly List<(double Along, double Height)> _tracks = [];

    public CrossingRoad(CrossingData data, TrackGraph graph)
    {
        Data = data;
        _points = data.Road.Select(p => new Point(p[0], p[1])).ToArray();
        _distances = new double[_points.Length];
        for (var i = 1; i < _points.Length; i++) _distances[i] = _distances[i - 1] + (_points[i] - _points[i - 1]).Length;

        var nodes = data.Nodes.ToHashSet();
        foreach (var node in graph.Data.Nodes.Where(n => nodes.Contains(n.Id)))
        {
            var place = new Point(node.X, node.Z);
            if (graph.Nearest(place) is { } point) _tracks.Add((Project(place), graph.Height(point)));
        }
        _tracks.Sort();
    }

    public CrossingData Data { get; }
    public double Length => _distances[^1];
    /// <summary>Where the first and the last track cross the road.</summary>
    public (double First, double Last) Tracks => (_tracks[0].Along, _tracks[^1].Along);

    public Point At(double along)
    {
        var i = Piece(along);
        return _points[i] + (_points[i + 1] - _points[i]) * ((along - _distances[i]) / Math.Max(_distances[i + 1] - _distances[i], 1e-9));
    }

    /// <summary>The direction of the road, evened out over a few metres so that its edges do not jump at corners.</summary>
    public Point DirectionAt(double along)
    {
        var d = At(Math.Min(along + 2, Length)) - At(Math.Max(along - 2, 0));
        return d * (1 / Math.Max(d.Length, 1e-9));
    }

    /// <summary>How far the nearest track is, along the road.</summary>
    public double ToTrack(double along) => _tracks.Min(t => Math.Abs(t.Along - along));

    /// <summary>Height of the rails, between two tracks in a straight line from one to the other.</summary>
    public double RailHeight(double along)
    {
        for (var i = 1; i < _tracks.Count; i++)
            if (along < _tracks[i].Along && along > _tracks[i - 1].Along)
            {
                var (a, b) = (_tracks[i - 1], _tracks[i]);
                return a.Height + (b.Height - a.Height) * (along - a.Along) / (b.Along - a.Along);
            }
        return along <= _tracks[0].Along ? _tracks[0].Height : _tracks[^1].Height;
    }

    private int Piece(double along)
    {
        var i = Array.BinarySearch(_distances, along);
        return Math.Clamp(i < 0 ? ~i - 1 : i, 0, _points.Length - 2);
    }

    private double Project(Point place)
    {
        var (best, nearest) = (0.0, double.PositiveInfinity);
        for (var i = 0; i + 1 < _points.Length; i++)
        {
            var step = _points[i + 1] - _points[i];
            var from = place - _points[i];
            var t = Math.Clamp((from.X * step.X + from.Z * step.Z) / Math.Max(step.X * step.X + step.Z * step.Z, 1e-9), 0, 1);
            if ((from - step * t).Length is var distance && distance < nearest) (best, nearest) = (_distances[i] + step.Length * t, distance);
        }
        return best;
    }
}

/// <summary>Barriers, lights and crosses of the level crossings as simple placeholders.</summary>
public partial class CrossingView : Node3D
{
    private const double BeforeTrack = 4.5;     // m from the middle of the outermost track
    private const float BoomHeight = 1.0f, Stripe = 0.6f;

    private static readonly StandardMaterial3D White = Draw.Material(new Color(0.92f, 0.92f, 0.92f));
    private static readonly StandardMaterial3D Red = Draw.Material(new Color(0.8f, 0.08f, 0.06f));
    private static readonly StandardMaterial3D Grey = Draw.Material(new Color(0.45f, 0.46f, 0.48f));
    private static readonly StandardMaterial3D Black = Draw.Material(new Color(0.05f, 0.05f, 0.05f));
    private static readonly StandardMaterial3D Glow = new()
    {
        AlbedoColor = new Color(1, 0.1f, 0.05f),
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        DisableFog = true,
    };

    private readonly List<(LevelCrossing Crossing, List<Node3D> Booms, List<Node3D> Lamps)> _views = [];
    private double _time;

    public CrossingView(LevelCrossings crossings, TrackGraph graph)
    {
        foreach (var crossing in crossings.All) Build(crossing, new CrossingRoad(crossing.Data, graph));
    }

    private void Build(LevelCrossing crossing, CrossingRoad road)
    {
        var data = crossing.Data;
        var (booms, lamps) = (new List<Node3D>(), new List<Node3D>());
        var (first, last) = road.Tracks;
        // Seen by somebody on the road coming towards the tracks, from both sides.
        foreach (var (along, sense) in new[] { (first - BeforeTrack, 1), (last + BeforeTrack, -1) })
        {
            if (along < 0 || along > road.Length) continue;
            var (place, forward) = (road.At(along), road.DirectionAt(along) * sense);
            var site = new Node3D
            {
                // Local -Z is towards the tracks and +X to the right.
                Position = new Vector3((float)place.X, (float)road.RailHeight(along) - 0.3f, (float)place.Z),
                Rotation = new Vector3(0, (float)Math.Atan2(-forward.X, -forward.Z), 0),
            };
            AddChild(site);
            var edge = (float)data.Width / 2 + 0.5f;

            if (data.Crosses || data.Lights) Draw.Box(site, new Vector3(0.09f, 2.6f, 0.09f), new Vector3(edge + 0.5f, 1.1f, 0.3f), Grey);
            foreach (var angle in data.Crosses ? new[] { 45f, -45f } : [])
            {
                var arm = Draw.Box(site, new Vector3(1.1f, 0.13f, 0.03f), new Vector3(edge + 0.5f, 2.2f, 0.37f), White);
                arm.RotationDegrees = new Vector3(0, 0, angle);
                foreach (var end in new[] { -0.45f, 0.45f }) Draw.Box(arm, new Vector3(0.2f, 0.132f, 0.032f), new Vector3(end, 0, 0), Red);
            }
            if (data.Lights)
            {
                Draw.Box(site, new Vector3(0.35f, 0.35f, 0.12f), new Vector3(edge + 0.5f, 1.45f, 0.36f), Black);
                var lamp = new MeshInstance3D
                {
                    Mesh = new SphereMesh { Radius = 0.12f, Height = 0.24f, Material = Glow },
                    Position = new Vector3(edge + 0.5f, 1.45f, 0.42f),
                    Visible = false,
                };
                site.AddChild(lamp);
                lamps.Add(lamp);
            }

            if (data.Barrier is null) continue;
            booms.Add(Boom(site, edge, data.Barrier == "half" && data.Width > 4 ? (float)data.Width / 2 : (float)data.Width + 0.4f));
        }
        _views.Add((crossing, booms, lamps));
    }

    /// <summary>A striped pole on a post at the right edge of the road. Returns the part that turns.</summary>
    private static Node3D Boom(Node3D site, float edge, float length)
    {
        Draw.Box(site, new Vector3(0.35f, 1.7f, 0.35f), new Vector3(edge, 0.45f, 0), Grey);
        var hinge = new Node3D { Position = new Vector3(edge, BoomHeight + 0.2f, 0) };
        site.AddChild(hinge);
        for (var i = 0; i * Stripe < length; i++)
        {
            var piece = Math.Min(Stripe, length - i * Stripe);
            Draw.Box(hinge, new Vector3(piece, 0.12f, 0.08f), new Vector3(-0.2f - i * Stripe - piece / 2, 0, 0), i % 2 == 0 ? Red : White);
        }
        return hinge;
    }

    public override void _Process(double delta)
    {
        _time += delta;
        foreach (var (crossing, booms, lamps) in _views)
        {
            // Upright when open. The booms reach to the left, so they turn clockwise as seen from the road.
            foreach (var boom in booms) boom.Rotation = new Vector3(0, 0, (float)(-(1 - crossing.Closed) * Math.PI / 2 * 0.95));
            foreach (var lamp in lamps) lamp.Visible = crossing.Warning && _time % 1 < 0.5;
        }
    }
}
