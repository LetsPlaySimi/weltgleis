using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Weltgleis.Game.Touch;

/// <summary>Something that a finger has taken hold of. Places are on the screen, in points.</summary>
public interface IHeld
{
    void MoveTo(Vector2 place);
    void LetGo();
}

/// <summary>
/// Follows every finger from where it comes down until it goes up. The engine gives only the first finger to buttons; here each has
/// something of its own, so that one can hold a lever while another looks around.
/// </summary>
/// <param name="takers">Asked in this order when a finger comes down on nothing else. The first that has something there gets it.</param>
public partial class Fingers(params Func<Vector2, IHeld?>[] takers) : Node
{
    private readonly Dictionary<int, IHeld> _held = [];

    /// <summary>For things that notice themselves when a finger comes down on them.</summary>
    public void Hold(int finger, IHeld held)
    {
        LetGo(finger);
        _held[finger] = held;
    }

    // Before all others, because a finger may go up over something else than what it holds.
    public override void _Input(InputEvent input)
    {
        switch (input)
        {
            case InputEventScreenDrag drag when _held.TryGetValue(drag.Index, out var held): held.MoveTo(drag.Position); break;
            case InputEventScreenTouch { Pressed: false } touch when _held.ContainsKey(touch.Index): LetGo(touch.Index); break;
            default: return;
        }
        GetViewport()?.SetInputAsHandled();
    }

    public override void _UnhandledInput(InputEvent input)
    {
        if (!TouchMode.IsOn || input is not InputEventScreenTouch { Pressed: true } touch) return;
        LetGo(touch.Index);
        foreach (var taker in takers)
        {
            if (taker(touch.Position) is not { } held) continue;
            _held[touch.Index] = held;
            GetViewport().SetInputAsHandled();
            return;
        }
    }

    /// <summary>When the game goes to the background or its page is closed, nobody says that the fingers went up.</summary>
    public override void _Notification(int what)
    {
        if (what is not ((int)NotificationApplicationPaused or (int)NotificationDisabled or (int)NotificationExitTree)) return;
        foreach (var finger in _held.Keys.ToList()) LetGo(finger);
    }

    private void LetGo(int finger)
    {
        if (_held.Remove(finger, out var held)) held.LetGo();
    }
}

/// <summary>One finger moves something, two also make it larger or smaller, and a short touch is a tap.</summary>
/// <param name="move">By how much.</param>
/// <param name="zoom">How many times larger, and around which place.</param>
public sealed class Gesture(Action<Vector2> move, Action<float, Vector2> zoom, Action<Vector2>? tap = null)
{
    private const float TapReach = 12; // points that a finger may move and still tap

    private readonly List<Finger> _fingers = [];

    public IHeld Take(Vector2 place)
    {
        var finger = new Finger(this, place);
        _fingers.Add(finger);
        // Two fingers never tap.
        if (_fingers.Count > 1) foreach (var other in _fingers) other.CanTap = false;
        return finger;
    }

    private (Vector2 Centre, float Spread) Now()
    {
        var centre = _fingers.Aggregate(Vector2.Zero, (sum, f) => sum + f.Place) / _fingers.Count;
        return (centre, _fingers.Average(f => f.Place.DistanceTo(centre)));
    }

    private sealed class Finger(Gesture gesture, Vector2 place) : IHeld
    {
        private readonly Vector2 _start = place;
        public Vector2 Place { get; private set; } = place;
        public bool CanTap { get; set; } = true;

        public void MoveTo(Vector2 place)
        {
            var before = gesture.Now();
            if (CanTap && place.DistanceTo(_start) < TapReach && gesture._tap is not null) return;
            (Place, CanTap) = (place, false);
            var after = gesture.Now();
            gesture._move(after.Centre - before.Centre);
            if (before.Spread > 1 && after.Spread > 1) gesture._zoom(after.Spread / before.Spread, after.Centre);
        }

        public void LetGo()
        {
            gesture._fingers.Remove(this);
            if (CanTap) gesture._tap?.Invoke(_start);
        }
    }

    private readonly Action<Vector2> _move = move;
    private readonly Action<float, Vector2> _zoom = zoom;
    private readonly Action<Vector2>? _tap = tap;
}
