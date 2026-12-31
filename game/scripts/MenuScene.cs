using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Weltgleis.Core.Looks;
using Weltgleis.Core.Network;
using Weltgleis.Core.Terrain;
using Weltgleis.Core.Track;
using Weltgleis.Core.Vehicles;
using Weltgleis.Geo.Trains;
using Weltgleis.Game.Models;
using Weltgleis.Game.Trains;

namespace Weltgleis.Game;

/// <summary>
/// The picture for the main menu: five tracks that come towards the camera with a train on each, made by the same code as
/// the game, so that it can be taken again when the graphics change. Runs as a scene of its own, saves the picture to the
/// file after --out and quits. See docs/menu-picture.md.
/// </summary>
public sealed partial class MenuScene : Node3D
{
    private const float Spacing = 4.7f, GroundHeight = -0.95f;
    private static readonly GeoFrame Frame = new(51.1632, 6.4397); // only says where north is and where the globe curves

    /// <summary>The track counted from the middle, the distance of the train from the camera, and its vehicles from the front.</summary>
    private static readonly (int Track, float Front, string[] Vehicles)[] Trains =
    [
        (-2, 13.5f, ["class-245/kuestentakt", "ic-coach/wb-intercity", "ic-coach/wb-intercity"]),
        (-1, 17.5f, ["class-101/wb-intercity", "ic-coach/wb-intercity", "ic-coach/wb-intercity", "ic-coach/wb-intercity"]),
        (0, 22, ["class-193/flexi-train", "ic-coach/flexi-train", "ic-coach/flexi-train", "ic-coach/flexi-train"]),
        (1, 17.5f, ["double-deck-driving-trailer/heidetakt", "double-deck-coach/heidetakt", "double-deck-coach/heidetakt"]),
        (2, 13.5f, ["class-193/hbb-alpine", "ic-coach/flexi-train-stripe", "ic-coach/flexi-train-stripe"]),
    ];

    private readonly Library _library = new();

    public override void _Ready() => _ = Run();

    // As in Main: static fields would keep them until after the engine has gone.
    public override void _ExitTree()
    {
        _library.Models.Clear();
        Graphics.Forget();
    }

    private async Task Run()
    {
        var failed = true;
        try
        {
            var file = Main.Option("--out") ?? throw new InvalidOperationException("Say where the picture goes: --out FILE.png");
            Graphics.Apply(GetViewport());
            Build();
            var camera = new Camera3D { Fov = 48, Near = 0.1f, Far = 5000, Position = new Vector3(0, 3, 0), RotationDegrees = new Vector3(-1.5f, 0, 0), Current = true };
            AddChild(camera);
            // Lets the sky light, the levels of detail and the effects that gather over frames settle.
            for (var i = 0; i < 240; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            var error = GetViewport().GetTexture().GetImage().SavePng(file);
            if (error != Error.Ok) throw new InvalidOperationException($"Cannot write {file}: {error}");
            GD.Print($"Menu picture: {file}");
            failed = false;
        }
        catch (Exception e)
        {
            GD.PrintErr(e.Message);
        }
        GetTree().Quit(failed ? 1 : 0);
    }

    private void Build()
    {
        var look = Library.LoadLooks()[0];
        Skins.SetGlobe(Frame);
        Daylight.Add(this);
        // The trains further back still cast their shadows.
        foreach (var sun in GetChildren().OfType<DirectionalLight3D>()) sun.DirectionalShadowMaxDistance = 300;
        var field = new LodField();
        AddChild(field);

        // Seven tracks, one more on each side than there are trains. The outer two have no wire.
        var nodes = new List<NodeData>();
        var ways = new List<WayData>();
        for (var track = -3; track <= 3; track++)
        {
            var first = nodes.Count + 1;
            for (var z = 40; z >= -900; z -= 10) nodes.Add(new(nodes.Count + 1, track * Spacing, z));
            ways.Add(new() { Id = 10 + ways.Count, Nodes = [.. Enumerable.Range(first, nodes.Count - first + 1).Select(i => (long)i)], Electrified = Math.Abs(track) < 3 });
        }
        var graph = new TrackGraph(new NetworkData
        {
            Format = NetworkData.CurrentFormat,
            Name = "Menu",
            Attribution = "",
            OriginLatitude = Frame.Latitude,
            OriginLongitude = Frame.Longitude,
            From = "",
            To = "",
            Nodes = [.. nodes],
            Ways = [.. ways],
            Stations = [],
        });
        var stream = new TrackStream(TrackStream.Prepare(TrackModel.Lay(graph, NetworkView.Poses, Frame, look.Sleepers), Frame, Vector3.Zero), field);
        AddChild(stream);
        foreach (var _ in stream.Build()) { }
        var catenary = new CatenaryView();
        AddChild(catenary);
        foreach (var _ in catenary.Build(CatenaryView.Prepare(Catenary.Build(graph), Frame, look.Masts), field)) { }
        AddChild(new MeshInstance3D { Mesh = new PlaneMesh { Size = new Vector2(4000, 4000), Material = Materials.Of("ground") }, Position = new Vector3(0, GroundHeight - 0.02f, 0) });
        AddTrees(field);
        AddTrains();
    }

    /// <summary>A wood on both sides, the same every time. In batches by distance, as a batch has one level of detail.</summary>
    private static void AddTrees(LodField field)
    {
        var random = new Random(7);
        for (var from = -30f; from > -900; from -= 40)
            foreach (var side in new[] { -1, 1 })
            {
                var batch = new LodBatch(side * 45, from - 20);
                for (var i = 0; i < 22; i++)
                {
                    var at = new Vector3(side * (23 + (float)random.NextDouble() * 55), GroundHeight, from - (float)random.NextDouble() * 40);
                    var species = random.NextDouble() < 0.7 ? "oak" : "birch";
                    var variant = random.Next(3);
                    var size = 0.9f + (float)random.NextDouble() * 0.6f;
                    batch.Add(TreeModel.KindOf(species, variant), new Transform3D(new Basis(Vector3.Up, Mathf.Tau * (float)random.NextDouble()).Scaled(Vector3.One * size), at),
                        TreeModel.ToLook(species, variant, (float)random.NextDouble(), (float)random.NextDouble()));
                }
                field.Show(batch);
            }
    }

    private void AddTrains()
    {
        var all = Trains.Select(t => _library.Find([.. t.Vehicles.Select(v => new PlannedVehicle(v.Split('/')[0], v.Split('/')[1], false))])).ToArray();
        var missing = Trains.Zip(all).Where(p => p.Second.Count < p.First.Vehicles.Length).SelectMany(p => p.First.Vehicles).Distinct().ToArray();
        if (missing.Length > 0) throw new InvalidOperationException($"Not all of these vehicles are here (see --vehicles): {string.Join(", ", missing)}");
        _library.Models.Prepare([.. all.SelectMany(c => c)]);

        var random = new Random(3);
        foreach (var (train, carriages) in Trains.Zip(all))
        {
            var z = -train.Front;
            foreach (var carriage in carriages)
            {
                var length = (float)carriage.Definition.Length;
                var parts = _library.Models.Make(carriage) ?? throw new InvalidOperationException($"No model: {carriage.Name}");
                var half = (float)carriage.Definition.RunningGear.BogieSpacing / 2;
                var unit = new Node3D { Position = new Vector3(train.Track * Spacing, 0, z - length / 2), RotationDegrees = new Vector3(0, 180, 0) };
                AddChild(unit);
                unit.AddChild(parts.Body);
                // A little used, not as from the factory.
                var coat = new WearView.Coat(parts.Form, VehicleWear.Throw(new WearRange(0.15, 0.25), random), new(length / 2, half));
                WearView.Cover(parts.Body, parts.Body.Transform, coat);
                if (parts.Bogies is { } bogies)
                    for (var end = 0; end < 2; end++)
                    {
                        unit.AddChild(bogies[end]);
                        bogies[end].Position = new Vector3(0, 0, end == 0 ? -half : half);
                        WearView.Cover(bogies[end], bogies[end].Transform, coat);
                    }
                z -= length;
            }
        }
    }
}
