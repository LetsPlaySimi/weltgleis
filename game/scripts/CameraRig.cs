using Godot;

namespace Weltgleis.Game;

/// <summary>Chase camera behind the leading vehicle (right mouse button turns, wheel zooms) and cab view (the wheel looks closer).</summary>
public partial class CameraRig : Node3D
{
    private readonly TrainView _train;
    // On its own, because its place among the others would be rounded to that of the route.
    private readonly Camera3D _camera = new() { Far = 5000, Current = true, TopLevel = true };
    private float _yaw = 0.35f, _pitch = 0.3f, _distance = 28, _cabFov = WidestCab;
    private Vector2 _look;
    private const float WidestCab = 70, NarrowestCab = 20;

    public CameraRig(TrainView train)
    {
        _train = train;
        AddChild(_camera);
    }

    public bool InCab { get; private set; }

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

    public override void _UnhandledInput(InputEvent input)
    {
        if (input is InputEventMouseMotion motion && Input.IsMouseButtonPressed(MouseButton.Right))
        {
            if (InCab)
            {
                _look = (_look - motion.Relative * 0.004f).Clamp(new Vector2(-2, -0.7f), new Vector2(2, 0.7f));
            }
            else
            {
                _yaw -= motion.Relative.X * 0.005f;
                _pitch = Mathf.Clamp(_pitch + motion.Relative.Y * 0.005f, 0.02f, 1.4f);
            }
        }
        else if (input is InputEventMouseButton { Pressed: true } button)
        {
            // Over a lever the wheel belongs to the lever.
            if (InCab && _train.IsLeverAt(button.Position)) return;
            var closer = button.ButtonIndex == MouseButton.WheelUp ? 0.9f : button.ButtonIndex == MouseButton.WheelDown ? 1.1f : 1;
            if (InCab) _cabFov = Mathf.Clamp(_cabFov * closer, NarrowestCab, WidestCab);
            else if (button.ButtonIndex == MouseButton.WheelUp) _distance = Mathf.Max(10, _distance * 0.9f);
            else if (button.ButtonIndex == MouseButton.WheelDown) _distance = Mathf.Min(300, _distance * 1.1f);
        }
    }

    public void Update(double delta)
    {
        var body = _train.LeadBody.GlobalTransform;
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
