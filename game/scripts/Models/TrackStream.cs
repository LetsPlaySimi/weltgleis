using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using Weltgleis.Core.Looks;

namespace Weltgleis.Game.Models;

/// <summary>
/// The track with all its details. A route has hundreds of kilometres of rails and a million sleepers, so only a simple bed is there
/// all the time. Sleepers, stones and the finer shapes are computed in the background for what is around the camera, and thrown
/// away again behind it.
/// </summary>
internal partial class TrackStream : Node3D
{
    private const float NearReach = 290, Keep = 60; // m
    private const float Step = 12;                  // m that the camera moves until somebody looks again what is needed
    private const int PerFrame = 6;                 // finished stretches that are handed to the graphics card in one frame

    /// <summary>What was computed before the drive.</summary>
    internal sealed record Plan(List<TrackModel.Stretch> Stretches, (ModelBuilder.Shape Bed, ModelBuilder.Shape Rails)[] Coarse, GeoFrame Frame, Dictionary<int, Made> First);

    /// <summary>Details of a stretch, either the shapes or the sleepers.</summary>
    internal sealed record Made((ModelBuilder.Shape Bed, ModelBuilder.Shape? Fine, ModelBuilder.Shape Simple)? Near, LodBatch? Sleepers);

    private sealed class Shown
    {
        public required Vector3 Centre { get; init; }
        public MeshInstance3D? Coarse { get; set; }
        public Node3D? Near { get; set; }
        public LodBatch? Sleepers { get; set; }
        public bool WantsNear { get; set; }
        public bool WantsSleepers { get; set; }
    }

    private readonly Plan _plan;
    private readonly LodField _field;
    private readonly Shown[] _shown;
    private readonly bool _finest = !Graphics.SkipsFinest;
    private readonly ConcurrentQueue<(int Index, bool Sleepers, Made Made)> _ready = [];
    private readonly CancellationTokenSource _stop = new();
    // Two at a time are enough for the fastest train and leave the processor to the others.
    private readonly SemaphoreSlim _workers = new(2);
    private Vector3 _lookedAt = new(float.NaN, 0, 0);

    public TrackStream(Plan plan, LodField field)
    {
        (_plan, _field) = (plan, field);
        _shown = [.. plan.Stretches.Select(s => new Shown { Centre = s.Centre })];
    }

    private static float SleeperReach => TrackModel.SeesSleepers + 60;

    /// <summary>Takes seconds; meant for the background.</summary>
    /// <param name="start">Where everything has to be ready when the game appears.</param>
    public static Plan Prepare(List<TrackModel.Stretch> stretches, GeoFrame frame, Vector3 start)
    {
        var finest = !Graphics.SkipsFinest;
        var coarse = new (ModelBuilder.Shape, ModelBuilder.Shape)[stretches.Count];
        Parallel.For(0, stretches.Count, i => coarse[i] = TrackModel.Coarse(stretches[i], frame));
        var first = new ConcurrentDictionary<int, Made>();
        Parallel.For(0, stretches.Count, i =>
        {
            var away = Away(stretches[i].Centre, start);
            if (away < SleeperReach) first[i] = new(away < NearReach ? TrackModel.Near(stretches[i], frame, finest) : null, TrackModel.Sleepers(stretches[i], frame));
        });
        return new(stretches, coarse, frame, new(first));
    }

    private static float Away(Vector3 a, Vector3 b) => new Vector2(a.X - b.X, a.Z - b.Z).Length() - 50;

    /// <summary>Makes the nodes step by step.</summary>
    public IEnumerable<double> Build()
    {
        for (var i = 0; i < _shown.Length; i++)
        {
            _shown[i].Coarse = TrackModel.ShowCoarse(this, _shown[i].Centre, _plan.Coarse[i].Bed, _plan.Coarse[i].Rails);
            _plan.Coarse[i] = default;
            yield return 0.7 * i / _shown.Length;
        }
        foreach (var (i, made) in _plan.First)
        {
            (_shown[i].WantsNear, _shown[i].WantsSleepers) = (made.Near is not null, true);
            Show(i, made);
            yield return 0.9;
        }
        _plan.First.Clear();
    }

    private void Show(int i, Made made)
    {
        var shown = _shown[i];
        if (made.Near is { } near && shown is { WantsNear: true, Near: null })
        {
            shown.Near = TrackModel.ShowNear(this, shown.Centre, near);
            shown.Coarse!.Visible = false;
        }
        if (made.Sleepers is { } sleepers && shown is { WantsSleepers: true, Sleepers: null }) _field.Show(shown.Sleepers = sleepers);
    }

    public override void _Process(double delta)
    {
        for (var k = 0; k < PerFrame && _ready.TryDequeue(out var done); k++) Show(done.Index, done.Made);
        if (GetViewport().GetCamera3D() is not { } camera) return;
        var eye = ToLocal(camera.GlobalPosition);
        if (_lookedAt.DistanceSquaredTo(eye) < Step * Step) return; // false if it is not a number
        _lookedAt = eye;
        var wanted = new List<(float Away, int Index, bool Sleepers)>();
        for (var i = 0; i < _shown.Length; i++)
        {
            var shown = _shown[i];
            var away = Away(shown.Centre, eye);
            if (away < NearReach && !shown.WantsNear)
            {
                shown.WantsNear = true;
                wanted.Add((away, i, false));
            }
            else if (away > NearReach + Keep && shown.WantsNear)
            {
                shown.WantsNear = false;
                shown.Near?.QueueFree();
                shown.Near = null;
                shown.Coarse!.Visible = true;
            }
            if (away < SleeperReach && !shown.WantsSleepers)
            {
                shown.WantsSleepers = true;
                wanted.Add((away, i, true));
            }
            else if (away > SleeperReach + Keep && shown.WantsSleepers)
            {
                shown.WantsSleepers = false;
                if (shown.Sleepers is { } old) _field.Hide(old);
                shown.Sleepers = null;
            }
        }
        foreach (var (_, i, sleepers) in wanted.Order()) _ = Compute(i, sleepers);
    }

    private async Task Compute(int i, bool sleepers)
    {
        try
        {
            await _workers.WaitAsync(_stop.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        try
        {
            // The camera may have gone on meanwhile.
            if (_stop.IsCancellationRequested || !(sleepers ? _shown[i].WantsSleepers : _shown[i].WantsNear)) return;
            var stretch = _plan.Stretches[i];
            _ready.Enqueue((i, sleepers, await Task.Run(() => sleepers
                ? new Made(null, TrackModel.Sleepers(stretch, _plan.Frame))
                : new Made(TrackModel.Near(stretch, _plan.Frame, _finest), null)).ConfigureAwait(false)));
        }
        catch (Exception e)
        {
            GD.PushError($"Track: {e}");
        }
        finally
        {
            _workers.Release();
        }
    }

    public override void _ExitTree() => _stop.Cancel();
}
