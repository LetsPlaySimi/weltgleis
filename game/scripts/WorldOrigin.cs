using Godot;
using Weltgleis.Core.Looks;

namespace Weltgleis.Game;

/// <summary>
/// Keeps the train near the origin of the engine. That calculates with 32 bits, so 10 km away from the origin places are
/// only good to a millimetre, and everything in a cab would tremble. When the train has gone too far, all that stands in the world is moved
/// back, together with the train. Inside the nodes nothing changes: their children have the coordinates of the route, and
/// <see cref="Node3D.ToLocal"/> of such a node gives them for a place on the screen.
/// </summary>
internal sealed class WorldOrigin(GeoFrame frame, params Node3D[] world)
{
    private const float Reach = 800; // m, there places are good to 0.06 mm
    private const float Step = 256;  // m

    /// <summary>What the coordinates of the route are at the origin of the engine.</summary>
    public Vector3 Place { get; private set; }

    /// <param name="at">Where the train is, in the coordinates of the route.</param>
    public void Follow(Vector3 at)
    {
        var away = at - Place;
        if (new Vector2(away.X, away.Z).Length() < Reach) return;
        MoveTo(new Vector3(Mathf.Round(at.X / Step) * Step, 0, Mathf.Round(at.Z / Step) * Step));
    }

    /// <summary>Everything back to where it was, for whoever shows the route next.</summary>
    public void Reset() => MoveTo(Vector3.Zero);

    private void MoveTo(Vector3 place)
    {
        Place = place;
        foreach (var node in world)
            if (GodotObject.IsInstanceValid(node)) node.Position = -place;
        Models.Skins.SetGlobe(frame, place);
    }
}
