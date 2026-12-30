using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Weltgleis.Core.Network;
using Weltgleis.Geo.Packs;

namespace Weltgleis.Game;

/// <summary>Everything that a pack has placed along a route.</summary>
public partial class PackView : Node3D
{
    private const double Around = 200; // m beyond the landscape of the route where things still count

    private readonly PackFileCache _files;
    // By identity: two trees may well be equal.
    private readonly Dictionary<PackObject, ObjectMesh.Result?> _shown = new(ReferenceEqualityComparer.Instance);

    internal PackView(Pack pack) => (Pack, _files) = (pack, new PackFileCache(pack));

    internal Pack Pack { get; private set; }

    internal IEnumerable<(PackObject Thing, Node3D Node, TerrainView.Shape Pick)> Things =>
        _shown.Where(s => s.Value is not null).Select(s => (s.Key, s.Value!.Node, s.Value.Pick));

    internal ObjectMesh.Result? Find(PackObject thing) => _shown.GetValueOrDefault(thing);

    /// <summary>Makes the nodes step by step.</summary>
    internal IEnumerable<int> Build(NetworkView route)
    {
        var maker = Maker(route);
        foreach (var thing in Pack.Changes.Objects)
        {
            Add(thing, route, maker);
            yield return 1;
        }
    }

    private ObjectMesh Maker(NetworkView route) => new(route.World.Network, route.Heights, _files);

    /// <summary>A thing that is not part of the pack yet, for a preview.</summary>
    internal ObjectMesh.Result? Preview(PackObject thing, NetworkView route) => Maker(route).Make(thing);

    private void Add(PackObject thing, NetworkView route, ObjectMesh maker)
    {
        if (!_shown.TryAdd(thing, null)) return;
        // A pack can reach further than this route.
        var ground = route.World.Layered.Terrain;
        if (!thing.Places.Select(p => PackLayer.ToLocal(route.World.Network, p)).Any(p => p.X > ground.MinX - Around && p.X < ground.MaxX + Around
                && p.Z > ground.MinZ - Around && p.Z < ground.MaxZ + Around)) return;
        try
        {
            _shown[thing] = maker.Make(thing);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            GD.PushWarning($"{Pack.Info.Id}, {thing.Kind}: {e.Message}");
        }
        if (_shown[thing] is { } made) AddChild(made.Node);
    }

    private void Remove(PackObject thing)
    {
        if (_shown.Remove(thing, out var made)) made?.Node.QueueFree();
    }

    /// <summary>Shows the pack as it is after an edit. What did not change stays.</summary>
    internal void Update(Pack pack, NetworkView route)
    {
        Pack = pack;
        var wanted = new HashSet<PackObject>(pack.Changes.Objects, ReferenceEqualityComparer.Instance);
        foreach (var gone in _shown.Keys.Where(k => !wanted.Contains(k)).ToList()) Remove(gone);
        var maker = Maker(route);
        foreach (var thing in pack.Changes.Objects) Add(thing, route, maker);
    }

    /// <summary>Puts things on the ground again where it has changed.</summary>
    internal void Settle(NetworkView route, IReadOnlyCollection<(Point At, double Radius)> places)
    {
        var maker = Maker(route);
        foreach (var thing in _shown.Keys.Where(k => k.On == HeightBase.Ground && k.Places.Select(p => PackLayer.ToLocal(route.World.Network, p))
                     .Any(p => places.Any(c => (c.At - p).Length < c.Radius + 60))).ToList())
        {
            Remove(thing);
            Add(thing, route, maker);
        }
    }

    public override void _Notification(int what)
    {
        if (what == NotificationPredelete) _files.Free();
    }
}
