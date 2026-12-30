using Godot;

namespace Weltgleis.Game.Cabin;

/// <summary>
/// The parts of the cab for vehicles without one, made of boxes. What they do is in content/cabs/plain.json. Like a model,
/// it faces +Z and has X to the left of the driver.
/// </summary>
internal static class PlainCab
{
    /// <summary>With its origin on the rails, below the eyes of the driver but in the middle of the vehicle.</summary>
    public static Node3D Build()
    {
        var cab = new Node3D { Name = "PlainCab" };
        var dark = Draw.Material(new Color(0.16f, 0.17f, 0.18f));
        var grey = Draw.Material(new Color(0.42f, 0.44f, 0.45f));
        var edge = Draw.Material(new Color(0.07f, 0.075f, 0.08f), 0.5f);

        Draw.Box(cab, new Vector3(2.8f, 0.1f, 2.6f), new Vector3(0, 1.4f, -0.2f), dark);    // floor
        Draw.Box(cab, new Vector3(2.8f, 0.9f, 0.5f), new Vector3(0, 2.05f, 0.95f), grey);   // desk
        Draw.Box(cab, new Vector3(2.8f, 0.15f, 1.4f), new Vector3(0, 4.05f, 0.5f), dark);   // roof
        foreach (var x in new[] { 1.4f, -0.15f, -1.4f })                                    // window pillars
            Draw.Box(cab, new Vector3(0.1f, 1.6f, 0.1f), new Vector3(x, 3.25f, 1.2f), dark);
        Part("driver_eye", new Vector3(0.5f, 3.2f, 0));

        Lever("lever_direct", 1.2f, Colors.Orange);
        Lever("lever_brake", 1.02f, Colors.Red);
        Lever("lever_direction", 0.14f, Colors.DimGray);
        Lever("lever_power", -0.04f, Colors.White);
        Button("button_sand", new Vector3(-0.22f, 2.5f, 0.86f), 0.045f, new Color(0.75f, 0.7f, 0.55f));
        Button("button_parking", new Vector3(-0.32f, 2.5f, 0.86f), 0.045f, new Color(0.6f, 0.1f, 0.08f));
        Button("lamp_slip", new Vector3(-0.22f, 2.5f, 0.95f), 0.025f, Colors.Black);
        Button("lamp_parking", new Vector3(-0.32f, 2.5f, 0.95f), 0.025f, Colors.Black);

        Screen("screen_speed", 0.75f);
        var keys = Screen("screen_drive", 0.35f);
        for (var i = 0; i < 5; i++)
        {
            var key = new Node3D { Name = $"key_{i + 1}", Position = new Vector3(0.128f - 0.064f * i, -0.16f, -0.012f) };
            keys.AddChild(key);
            Draw.Box(key, new Vector3(0.045f, 0.022f, 0.012f), Vector3.Zero, grey);
        }
        return cab;

        Node3D Part(string name, Vector3 place)
        {
            var part = new Node3D { Name = name, Position = place };
            cab.AddChild(part);
            return part;
        }

        void Lever(string name, float x, Color knob)
        {
            var pivot = Part(name, new Vector3(x, 2.45f, 0.8f));
            Draw.Box(pivot, new Vector3(0.03f, 0.2f, 0.03f), new Vector3(0, 0.1f, 0), dark);
            Draw.Box(pivot, new Vector3(0.09f, 0.05f, 0.06f), new Vector3(0, 0.21f, 0), Draw.Material(knob, 0.5f));
        }

        void Button(string name, Vector3 place, float size, Color colour) =>
            Draw.Box(Part(name, place), new Vector3(size, 0.03f, size), Vector3.Zero, Draw.Material(colour, 0.5f));

        // 0.32 x 0.24 m of picture in a frame that leans back.
        Node3D Screen(string name, float x)
        {
            var frame = new Node3D { Position = new Vector3(x, 2.7f, 1.02f), RotationDegrees = new Vector3(20, 0, 0) };
            cab.AddChild(frame);
            Draw.Box(frame, new Vector3(0.37f, 0.36f, 0.03f), new Vector3(0, -0.025f, 0.01f), edge);
            // A quad faces +Z, and the driver is at -Z.
            frame.AddChild(new MeshInstance3D { Name = name, Mesh = new QuadMesh { Size = new Vector2(0.32f, 0.24f) }, Position = new Vector3(0, 0.015f, -0.008f), RotationDegrees = new Vector3(0, 180, 0) });
            return frame;
        }
    }
}
