using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Weltgleis.Core.Looks;
using Weltgleis.Core.Network;
using Weltgleis.Core.Terrain;
using Weltgleis.Core.Track;
using Weltgleis.Game.Models;
using Weltgleis.Geo.Packs;

namespace Weltgleis.Game;

/// <summary>
/// Picture of an imported network: all its track, the landscape and the station names. It is made in two parts, so
/// that a loading screen can move meanwhile: the computing in the background, the nodes step by step.
/// </summary>
public partial class NetworkView : Node3D
{
    /// <summary>Metres from the camera to a station. Nearer than this, its name in the sky is too large and hides the picture.</summary>
    private const float ShowsNameFrom = 250;

    /// <summary>Everything that could be computed beforehand.</summary>
    internal sealed class Plan
    {
        public required RouteWorld World { get; init; }
        public TrackGraph Graph => World.Graph;
        public required Planting Planting { get; init; }
        public required HeightReference Heights { get; init; }
        public required TerrainShaper Shaper { get; init; }
        public required TerrainView.Plan Terrain { get; init; }
        public required LookStyle Look { get; init; }
        /// <summary>The track in the plain look, or none.</summary>
        public required IReadOnlyList<TrackPiece> Track { get; init; }
        public required TrackStream.Plan? DetailedTrack { get; init; }
        public required CatenaryLayout Catenary { get; init; }
        public required CatenaryView.Plan? DetailedCatenary { get; init; }
        public required RoadLayout Roads { get; init; }
        public required IReadOnlyList<PlatformPiece> Platforms { get; init; }
    }

    private TerrainView _terrain = null!;
    // Draws the models of everything that repeats.
    private LodField? _field;
    private Node3D? _roads, _bridges, _stations, _walls;

    /// <summary>The route as it is shown now.</summary>
    internal RouteWorld World { get; private set; } = null!;
    internal TerrainShaper Shaper { get; private set; } = null!;
    internal Planting Planting { get; private set; } = null!;
    internal HeightReference Heights { get; private set; } = null!;
    internal GeoFrame Frame { get; private set; } = null!;
    internal LookStyle Look { get; private set; } = null!;
    /// <summary>What was placed, one node for each pack.</summary>
    internal List<PackView> Packs { get; } = [];

    /// <summary>The platforms as they are drawn, for what stands on them.</summary>
    internal IReadOnlyList<PlatformPiece> Platforms { get; private set; } = [];

    /// <summary>Takes seconds; meant for the background.</summary>
    /// <param name="start">Where the landscape has to be ready first.</param>
    /// <param name="progress">Told how far it is, from 0 to 1.</param>
    internal static Plan Prepare(RouteWorld world, Point start, Action<double> progress)
    {
        var (graph, grid, scenery) = (world.Graph, world.Layered.Terrain, world.Layered.Scenery);
        var shaper = new TerrainShaper(grid, graph);
        var roads = new RoadLayout(scenery.Roads, graph, shaper.Height, shaper.Ground);
        var settings = Graphics.Current;
        var frame = GeoFrame.Of(graph.Data);
        var look = LookOf(scenery);
        var from = new Vector3((float)start.X, 0, (float)start.Z);
        if (settings.Trees) TreeModel.Prepare(look.Trees.Select(t => t.Species));
        progress(0.2);
        var planting = new Planting(scenery, graph, roads);
        var terrain = TerrainView.Prepare(grid, shaper, planting, graph, look, from);
        progress(0.5);
        var track = settings.Track ? [] : graph.Chains().ToList().AsParallel().AsOrdered()
            .SelectMany(chain => TrackMesh.Compute(Poses(graph, chain))).ToList();
        var detailedTrack = settings.Track ? TrackStream.Prepare(TrackModel.Lay(graph, Poses, frame, look.Sleepers), frame, from) : null;
        progress(0.8);
        var catenary = Catenary.Build(graph);
        progress(1);
        return new Plan
        {
            World = world,
            Planting = planting,
            Heights = new HeightReference(shaper, graph),
            Shaper = shaper,
            Terrain = terrain,
            Look = look,
            Track = track,
            DetailedTrack = detailedTrack,
            Catenary = catenary,
            DetailedCatenary = settings.Catenary ? CatenaryView.Prepare(catenary, frame, look.Masts) : null,
            Roads = roads,
            Platforms = PlatformLayout.Build(scenery.Platforms, graph)
        };
    }

    /// <summary>What things look like in the country of the route. The platforms know in which one it is.</summary>
    internal static LookStyle LookOf(Scenery scenery) => LookStyle.For(scenery.Platforms.Select(p => p.Country).FirstOrDefault(c => c.Length > 0) ?? "", Library.LoadLooks());

    /// <summary>Makes the nodes. Each step takes some milliseconds and returns how far it is, from 0 to 1.</summary>
    internal IEnumerable<double> Build(Plan plan)
    {
        var graph = plan.Graph;
        (World, Shaper, Planting, Heights) = (plan.World, plan.Shaper, plan.Planting, plan.Heights);
        (Frame, Look) = (GeoFrame.Of(graph.Data), plan.Look);
        Skins.SetGlobe(Frame);
        Daylight.Add(this);
        if (Graphics.Current.AnyDetail) AddChild(_field = new LodField());
        AddChild(_terrain = new TerrainView(plan.Terrain, _field));
        foreach (var step in _terrain.BuildFirst()) yield return 0.3 * step;
        AddChild(new BridgeView(graph, plan.Shaper));
        yield return 0.35;
        AddChild(new TunnelView(graph, plan.Shaper));
        yield return 0.4;
        AddChild(_roads = new CrossingRoadView(graph, plan.Shaper));
        AddChild(_bridges = new RoadBridgeView(plan.Roads, plan.Shaper));
        yield return 0.45;
        Platforms = plan.Platforms;
        AddChild(_stations = new StationView(plan.Platforms, Library.LoadStationStyles(), Frame));
        AddChild(_walls = new WallView(graph.Data.Walls ?? [], graph.Data.OriginHeight));
        yield return 0.5;
        for (var i = 0; i < plan.Track.Count; i++)
        {
            TrackMesh.Add(this, plan.Track[i]);
            yield return 0.5 + 0.35 * i / plan.Track.Count;
        }
        if (plan.DetailedTrack is { } detailed)
        {
            var stream = new TrackStream(detailed, _field!);
            AddChild(stream);
            foreach (var step in stream.Build()) yield return 0.5 + 0.35 * step;
        }
        var catenary = new CatenaryView();
        AddChild(catenary);
        foreach (var step in plan.DetailedCatenary is { } models ? catenary.Build(models, _field!) : catenary.Build(plan.Catenary)) yield return 0.85 + 0.15 * step;

        foreach (var station in graph.Data.Stations)
            AddChild(new Label3D
            {
                Text = station.Name,
                Position = new Vector3((float)station.X, (float)plan.Shaper.Height(station.X, station.Z) + 14, (float)station.Z),
                FontSize = 96,
                PixelSize = 0.04f,
                Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
                VisibilityRangeBegin = ShowsNameFrom,
            });
        foreach (var pack in plan.World.Packs)
        {
            var view = new PackView(pack);
            AddChild(view);
            Packs.Add(view);
            foreach (var _ in view.Build(this)) yield return 0.99;
        }
        yield return 1;
    }

    /// <summary>The route after an edit, computed and ready to be shown.</summary>
    internal sealed record Revision(RouteWorld World, TerrainShaper Shaper, Planting Planting, HeightReference Heights, RoadLayout Roads,
        IReadOnlyList<PlatformPiece> Platforms, TerrainView.Revision Terrain, IReadOnlyCollection<(Point At, double Radius)> Places);

    /// <summary>Computes the landscape again where it has changed. Meant for the background, one at a time.</summary>
    /// <param name="places">Circles in which something has changed.</param>
    internal Revision Revise(IReadOnlyList<Pack> packs, IReadOnlyCollection<(Point At, double Radius)> places)
    {
        var world = World.With(packs);
        var (grid, scenery) = (world.Layered.Terrain, world.Layered.Scenery);
        var shaper = new TerrainShaper(grid, world.Graph);
        var roads = new RoadLayout(scenery.Roads, world.Graph, shaper.Height, shaper.Ground);
        var planting = new Planting(scenery, world.Graph, roads);
        var platforms = ReferenceEquals(scenery.Platforms, World.Layered.Scenery.Platforms) ? Platforms : PlatformLayout.Build(scenery.Platforms, world.Graph);
        return new(world, shaper, planting, Heights.With(shaper), roads, platforms, _terrain.Revise(grid, shaper, planting, places), places);
    }

    internal void Show(Revision revision)
    {
        (World, Shaper, Planting, Heights) = (revision.World, revision.Shaper, revision.Planting, revision.Heights);
        _terrain.Show(revision.Terrain);
        Replace(ref _roads, new CrossingRoadView(World.Graph, Shaper));
        Replace(ref _bridges, new RoadBridgeView(revision.Roads, Shaper));
        if (!ReferenceEquals(Platforms, revision.Platforms))
        {
            Platforms = revision.Platforms;
            Replace(ref _stations, new StationView(Platforms, Library.LoadStationStyles(), Frame));
        }
        Replace(ref _walls, new WallView(World.Network.Walls ?? [], World.Network.OriginHeight));
        foreach (var pack in Packs) pack.Settle(this, revision.Places);
    }

    private void Replace(ref Node3D? old, Node3D @new)
    {
        old?.QueueFree();
        AddChild(old = @new);
    }

    /// <summary>Ends the work that still goes on in the background, when the route is left.</summary>
    public void Stop() => _terrain?.Stop(); // null if opening failed

    internal static List<TrackPose> Poses(TrackGraph graph, List<int> chain) => chain.Select((point, i) =>
    {
        var d = graph[chain[Math.Min(i + 1, chain.Count - 1)]] - graph[chain[Math.Max(i - 1, 0)]];
        var (before, after) = (chain[Math.Max(i - 1, 0)], chain[Math.Min(i + 1, chain.Count - 1)]);
        var gradient = (graph.Height(after) - graph.Height(before)) / Math.Max(d.Length, 1e-9);
        return new TrackPose(graph[point].X, graph.Height(point), graph[point].Z, Math.Atan2(-d.X, -d.Z), gradient);
    }).ToList();
}
