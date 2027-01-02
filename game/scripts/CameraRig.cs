using Godot;
using Weltgleis.Game.Touch;

namespace Weltgleis.Game;

/// <summary>Chase camera behind the leading vehicle (right mouse button turns, wheel zooms) and cab view (the wheel looks closer). On a tablet one finger turns, two zoom.</summary>
public partial class CameraRig : Node3D
{
    private readonly TrainView _train;
    // On its own, because its place among the others would be rounded to that of the route.
    private readonly Camera3D _camera = new() { Far = 5000, Current = true, TopLevel = true };
    private float _yaw = 0.35f, _pitch = 0.3f, _distance = 28, _cabFov = WidestCab;
    private Vector2 _look;
    private const float WidestCab = 70, NarrowestCab = 20;

    private readonly Gesture _fingers;

    public CameraRig(TrainView train)
    {
        _train = train;
        _fingers = new Gesture(Turn, (factor, _) => Zoom(1 / factor));
        AddChild(_camera);
    }

    public bool InCab { get; private set; }
    /// <summary>Whether its picture is shown, and not that of a camera beside the line.</summary>
    public bool IsShown => _camera.Current;

    /// <summary>Turns the view to where it is wanted, in degrees. The last number is the angle of view in the cab and the distance outside.</summary>
    public void Look(bool cab, float yaw, float pitch, float? reach)
    {
        if (InCab != cab) Toggle();
        _camera.Current = true;
        if (cab) (_look, _cabFov) = (new Vector2(Mathf.DegToRad(yaw), Mathf.DegToRad(pitch)), reach ?? WidestCab);
        else (_yaw, _pitch, _distance) = (Mathf.DegToRad(yaw), Mathf.DegToRad(pitch), reach ?? 28);
    }

    public void Toggle()
    {
        InCab = !InCab;
        _look = Vector2.Zero;
        _train.ShowCab(InCab);
    }

    /// <summary>A finger that holds nothing else moves the camera.</summary>
    public IHeld Take(Vector2 place) => _fingers.Take(place);

    private void Turn(Vector2 way)
    {
        if (InCab)
        {
            // What is under the finger stays there.
            var share = Mathf.DegToRad(_cabFov) / GetViewport().GetVisibleRect().Size.Y;
            Look(way * share);
        }
        else Orbit(way);
    }

    private void Look(Vector2 angles) => _look = (_look + angles).Clamp(new Vector2(-2, -0.7f), new Vector2(2, 0.7f));

    private void Orbit(Vector2 way)
    {
        _yaw -= way.X * 0.005f;
        _pitch = Mathf.Clamp(_pitch + way.Y * 0.005f, 0.02f, 1.4f);
    }

    /// <param name="factor">Less than 1 comes closer.</param>
    private void Zoom(float factor)
    {
        if (InCab) _cabFov = Mathf.Clamp(_cabFov * factor, NarrowestCab, WidestCab);
        else _distance = Mathf.Clamp(_distance * factor, 10, 300);
    }

    public override void _ExitTree() => Models.MotionBlur.Current = null;

    public override void _UnhandledInput(InputEvent input)
    {
        if (input is InputEventMouseMotion motion && Input.IsMouseButtonPressed(MouseButton.Right))
        {
            if (InCab) Look(-motion.Relative * 0.004f);
            else Orbit(motion.Relative);
        }
        else if (input is InputEventMouseButton { Pressed: true } button)
        {
            // Over a lever the wheel belongs to the lever.
            if (InCab && _train.IsLeverAt(button.Position)) return;
            if (button.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown) Zoom(button.ButtonIndex == MouseButton.WheelUp ? 0.9f : 1.1f);
        }
    }

    public void Update(double delta)
    {
        var body = _train.LeadBody.GlobalTransform;
        // A camera beside the line does not ride along.
        Models.MotionBlur.Current = _camera.Current && Graphics.Current.MotionBlur > 0 ? _train.Ride() : null;
        if (InCab)
        {
            _camera.Fov = _cabFov;
            _camera.Near = 0.05f;
            _camera.GlobalTransform = body * new Transform3D(
                Basis.FromEuler(new Vector3(-0.1f + _look.Y, _look.X, 0)), _train.DriverEye);
            return;
        }
        _camera.Fov = 60;
        _camera.Near = 0.5f;
        // Follows the heading of the train; yaw and pitch are relative to it.
        var back = body.Basis.Z with { Y = 0 };
        var direction = back.Normalized().Rotated(Vector3.Up, _yaw);
        var target = body.Origin + new Vector3(0, 2.5f, 0);
        var position = target + direction * _distance * Mathf.Cos(_pitch)
            + Vector3.Up * _distance * Mathf.Sin(_pitch);
        _camera.LookAtFromPosition(position, target, Vector3.Up);
    }
}
