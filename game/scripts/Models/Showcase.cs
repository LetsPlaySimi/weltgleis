using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Weltgleis.Core.Looks;
using Weltgleis.Core.Network;
using Weltgleis.Core.Terrain;
using Weltgleis.Core.Track;

namespace Weltgleis.Game.Models;

/// <summary>
/// One small scene with all models, to judge them without a route: --showcase. It is made by the same code as the routes. W, A, S, D
/// and the right mouse button move the camera, Shift is faster, E and Q go up and down, Escape quits.
/// </summary>
internal partial class Showcase : Node3D
{
    // Rheydt Hauptbahnhof, so that everything has a real place.
    private static readonly GeoFrame Frame = new(51.1632, 6.4397);
    private static readonly LookStyle Look = Library.LoadLooks()[0];
    private const float TrackSpacing = 4, GroundHeight = -0.95f;

    private readonly Camera3D _camera = new() { Fov = 60, Far = 5000, Near = 0.05f, Current = true };
    private Vector2 _look;

    /// <summary>The middle between both tracks: straight, then a curve to the left with a radius of 900 m.</summary>
    private static TrackPose PoseAt(double s, double right = 0)
    {
        const double straight = 180, radius = 900;
        var bend = Math.Max(0, s - straight) / radius;
        var (x, z) = s < straight ? (0, -s) : (-radius * (1 - Math.Cos(bend)), -straight - radius * Math.Sin(bend));
        return new TrackPose(x + right * Math.Cos(bend), 0, z - right * Math.Sin(bend), bend, 0);
    }

    private static Point PointAt(double s, double right)
    {
        var pose = PoseAt(s, right);
        return new(pose.X, pose.Z);
    }

    public override void _Ready()
    {
        Skins.SetGlobe(Frame);
        Daylight.Add(this);
        var field = new LodField();
        AddChild(field);

        // Two tracks and a siding, whose sleepers are still of wood.
        var nodes = new List<NodeData>();
        var ways = new List<WayData>();
        foreach (var (side, from, to) in new[] { (-TrackSpacing / 2, -100, 700), (TrackSpacing / 2, -100, 700), (-1.5 * TrackSpacing - 0.5, -80, 160) })
        {
            var first = nodes.Count + 1;
            for (var s = from; s <= to; s += 10) nodes.Add(new(nodes.Count + 1, PointAt(s, side).X, PointAt(s, side).Z));
            ways.Add(new() { Id = 4 + ways.Count, Nodes = [.. Enumerable.Range(first, nodes.Count - first + 1).Select(i => (long)i)], Electrified = true, Service = ways.Count == 2 });
        }
        var graph = new TrackGraph(new NetworkData
        {
            Format = NetworkData.CurrentFormat,
            Name = "Showcase",
            Attribution = "",
            OriginLatitude = Frame.Latitude,
            OriginLongitude = Frame.Longitude,
            From = "",
            To = "",
            Nodes = [.. nodes],
            Ways = [.. ways],
            Stations = [],
        });
        var track = new TrackStream(TrackStream.Prepare(TrackModel.Lay(graph, NetworkView.Poses, Frame, Look.Sleepers), Frame, Vector3.Zero), field);
        AddChild(track);
        foreach (var _ in track.Build()) { }
        var catenary = new CatenaryView();
        AddChild(catenary);
        foreach (var _ in catenary.Build(CatenaryView.Prepare(Catenary.Build(graph), Frame, Look.Masts), field)) { }

        const double edge = TrackSpacing / 2 + PlatformLayout.EdgeDistance;
        var cuts = Enumerable.Range(-9, 22).Select(i => i * 5).ToList();
        AddChild(new StationView(PlatformLayout.Build(
            [new Platform("Rheydt Hauptbahnhof", "1", "DE", 0.76, 0.3, 0.8, [.. cuts.Select(s => PointAt(s, edge))], [.. cuts.Select(s => PointAt(s, edge + 5))])], graph),
            Library.LoadStationStyles(), Frame));
        AddSignals(field, Draw.ToTransform(PoseAt(105, TrackSpacing / 2 + 2.45)), 1);
        AddTrees(field);
        AddGallery(field);
        AddChild(new MeshInstance3D { Mesh = new PlaneMesh { Size = new Vector2(3000, 3000), Material = Materials.Of("ground") }, Position = new Vector3(0, GroundHeight - 0.02f, 0) });

        AddChild(_camera);
        _camera.Position = new Vector3(2, 3, 5);
        if (ViewTour.FromCommandLine(s => Draw.ToTransform(PoseAt(s, TrackSpacing / 2))) is { } tour) AddChild(tour);
    }

    private static Point ToPoint(Vector3 v) => new(v.X, v.Z);

    /// <summary>One signal for each shield that the country has, side by side, without light.</summary>
    private static void AddSignals(LodField field, Transform3D place, int count)
    {
        foreach (var ((_, style), i) in Look.Signals.Shields.Take(count).Select((s, i) => (s, i)))
        {
            var low = style.Height < 0.5;
            var parts = new SignalModel.Parts([new(style, low ? 0.6f : 5.2f)], [], [], low ? null : 3.35f, style.MastPlate ? 1.55f : null, low ? 0.6f : 5.3f, low, Look.Signals.MastPlate);
            var batch = new LodBatch(place.Origin.X, place.Origin.Z);
            batch.Add(SignalModel.KindOf(parts), new Transform3D(place.Basis, new Vector3(3 * i, 0, 0)), LodBatch.ToLook(Condition.Of(Variation.Of(i), Frame.AlongLine(ToPoint(place.Origin)))));
            field.Show(batch);
        }
    }

    private static void AddTree(LodBatch to, string species, int variant, Vector3 at, float size)
    {
        var thing = Frame.At(ToPoint(at));
        to.Add(TreeModel.KindOf(species, variant), new Transform3D(new Basis(Vector3.Up, Mathf.Tau * (float)thing.Value(43)).Scaled(Vector3.One * size), at),
            TreeModel.ToLook(species, variant, (float)thing.Value(42), (float)thing.Value(44)));
    }

    /// <summary>A mixed wood on the left that reaches to where trees are only pictures.</summary>
    private static void AddTrees(LodField field)
    {
        var plants = new List<Plant>();
        for (var s = -90; s < 420; s += 8)
            if (Variation.Of(s).Value(1) < 0.8 && PointAt(s + 5 * (Variation.Of(s).Value(2) - 0.5), -16 - 5 * Variation.Of(s).Value(3)) is var beside)
                plants.Add(new(beside.X, beside.Z, Variation.Of(s).Value(4) < 0.4 ? PlantKind.Bush : PlantKind.Broadleaf, 0, 0, 0));
        for (var x = 0; x < 60; x++)
            for (var z = -30; z < 90; z++)
            {
                var cell = Variation.Of(x * 1000L + z);
                if (cell.Value(1) > (x < 6 ? 0.3 : 0.75)) continue;
                plants.Add(new(-40 - x * 7 - 6 * cell.Value(2), -z * 7 - 6 * cell.Value(3), cell.Value(4) < 0.3 ? PlantKind.Conifer : cell.Value(4) < 0.4 ? PlantKind.Bush : PlantKind.Broadleaf, 0, 0, 0));
            }
        plants.RemoveAll(p => p.Z < -180 && p.X > -240 && Math.Abs(new Point(p.X + 900, p.Z + 180).Length - 900) < 14);
        var chosen = Stand.Choose(plants, Frame, Look.Trees, TreeModel.Variants);
        var batch = new LodBatch(0, 0);
        for (var i = 0; i < plants.Count; i++)
            AddTree(batch, Look.Trees[chosen[i].Species].Species, chosen[i].Variant, new((float)plants[i].X, GroundHeight, (float)plants[i].Z), 0.85f + 0.3f * (float)Variation.Of(i).Value(1));
        field.Show(batch);
        GD.Print($"{plants.Count} trees.");
    }

    /// <summary>Everything side by side, far to the right: all trees, all masts, all signals and platforms of several stations.</summary>
    private void AddGallery(LodField field)
    {
        var trees = new LodBatch(0, 0);
        for (var species = 0; species < Look.Trees.Length; species++)
            for (var variant = 0; variant < TreeModel.Variants(Look.Trees[species].Species); variant++)
                AddTree(trees, Look.Trees[species].Species, variant, new Vector3(80 + variant * 14, GroundHeight, -60 - species * 45), 1);
        field.Show(trees);

        var masts = new LodBatch(0, 0);
        for (var i = 0; i < 12; i++)
        {
            var place = new Vector3(82 + i * 4.5f, 0, -28);
            masts.Add(MastModel.KindFor(Frame.At(ToPoint(place)), Look.Masts), new Transform3D(Basis.Identity, place), LodBatch.ToLook(Condition.Of(Frame.At(ToPoint(place)), new(0.05 * i, 0.07 * i))));
        }
        field.Show(masts);
        AddSignals(field, new Transform3D(Basis.Identity, new Vector3(82, 0, -14)), 100);

        string[] stations = ["Rheydt Hauptbahnhof", "Mönchengladbach Hbf", "Kierspe", "Meinerzhagen", "Klanxbüll", "Morsum", "Angermund", "Köln-Longerich"];
        for (var i = 0; i < stations.Length; i++)
        {
            var x = 80 + i * 6.5f;
            var (centre, shape) = PlatformModel.Compute([.. Enumerable.Range(0, 5).Select(k => new PlatformModel.Cut(new Vector3(x, 0, 6 - 3 * k), new Vector3(x + 4.5f, 0, 6 - 3 * k)))], 0.76f,
                p => Frame.Surface(ToPoint(p)));
            var mesh = new MeshInstance3D { Mesh = shape.ToMesh(Materials.Of("paving")), Position = centre };
            var name = Variation.Of(stations[i]);
            PlatformModel.Dress(mesh, StationCharacter.Of(name, [.. Look.Platform.Pavings.Select(p => p.Weight)]), Look.Platform, name.Value(1));
            AddChild(mesh);
        }
    }

    public override void _UnhandledInput(InputEvent input)
    {
        if (input is InputEventMouseMotion motion && Input.IsMouseButtonPressed(MouseButton.Right))
            _look = (_look - motion.Relative * 0.003f).Clamp(new Vector2(float.MinValue, -1.5f), new Vector2(float.MaxValue, 1.5f));
        if (input is InputEventKey { Pressed: true, Keycode: Key.Escape }) GetTree().Quit();
    }

    public override void _Process(double delta)
    {
        if (!_camera.Current) return;
        _camera.Basis = Basis.FromEuler(new Vector3(_look.Y, _look.X, 0));
        float Axis(Key plus, Key minus) => (Input.IsKeyPressed(plus) ? 1 : 0) - (Input.IsKeyPressed(minus) ? 1 : 0);
        var move = new Vector3(Axis(Key.D, Key.A), Axis(Key.E, Key.Q), Axis(Key.S, Key.W));
        _camera.Position += _camera.Basis * move * (float)delta * (Input.IsKeyPressed(Key.Shift) ? 25 : 4);
    }
}
