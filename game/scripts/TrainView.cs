using System;
using System.Collections.Generic;
using Godot;
using Weltgleis.Core.Braking;
using Weltgleis.Core.Network;
using Weltgleis.Core.Simulation;
using Weltgleis.Core.Track;
using Weltgleis.Core.Vehicles;
using Weltgleis.Game.Trains;
using Weltgleis.Geo.Trains;

namespace Weltgleis.Game;

/// <summary>The models of the vehicles, or boxes on bogies in their colours, plus a very rough cab in the leading vehicle.</summary>
public partial class TrainView : Node3D
{
    private sealed record Unit(Vehicle Vehicle, Node3D Body, Node3D[] Bogies, List<Node3D> Wheelsets, bool HasModel);

    private readonly TrainSimulation _train;
    private readonly ILine _track;
    private readonly List<Unit> _units = [];
    private Node3D _combinedLever = null!, _brakeLever = null!, _directLever = null!;
    private Label3D _cabSpeed = null!;

    /// <param name="carriages">The vehicles of the train in the same order.</param>
    /// <param name="models">Has to be prepared for them.</param>
    public TrainView(TrainSimulation train, ILine track, IReadOnlyList<Carriage> carriages, VehicleModels models)
    {
        _train = train;
        _track = track;
        var steel = Draw.Material(new Color(0.12f, 0.12f, 0.13f), 0.5f);
        var mark = Draw.Material(new Color(0.9f, 0.9f, 0.9f));

        for (var i = 0; i < train.Vehicles.Count; i++)
        {
            var (vehicle, carriage) = (train.Vehicles[i], carriages[i]);
            var gear = vehicle.Definition.RunningGear;
            var body = new Node3D();
            var bogies = new[] { new Node3D(), new Node3D() };
            var wheelsets = new List<Node3D>();
            AddChild(body);
            var length = (float)vehicle.Definition.Length - 0.6f;
            // Turned vehicles run with their rear in front.
            var shell = new Node3D { Name = "Shell", RotationDegrees = new Vector3(0, vehicle.Turned ? 180 : 0, 0) };
            body.AddChild(shell);
            var parts = models.Make(carriage);
            if (parts is not null) shell.AddChild(parts.Body);
            else AddShell(shell, length, vehicle.Definition.Cabs, carriage.Vehicle.Info.Kind, carriage.Livery.Info.Paint ?? new() { Body = "#9aa0a5", Roof = "#7d8387" });
            if (parts is null && vehicle.Definition.Drive is { NeedsCatenary: true }) AddPantograph(shell, length, steel);
            var unit = new Unit(vehicle, body, bogies, wheelsets, parts?.Bogies is not null);
            _units.Add(unit);
            if (parts?.Bogies is { } own)
            {
                foreach (var bogie in bogies) AddChild(bogie);
                // The front bogie of a turned vehicle is the second one, and faces backwards.
                for (var end = 0; end < 2; end++)
                {
                    bogies[vehicle.Turned ? 1 - end : end].AddChild(own[end]);
                    if (vehicle.Turned) own[end].RotateY(Mathf.Pi);
                }
                wheelsets.AddRange(parts.Wheelsets);
                continue;
            }

            var radius = (float)gear.WheelDiameter / 2;
            foreach (var bogie in bogies)
            {
                AddChild(bogie);
                Draw.Box(bogie, new Vector3(2.2f, 0.3f, (float)gear.AxleSpacing + 0.8f), new Vector3(0, radius + 0.2f, 0), steel);
                for (var axle = -1; axle <= 1; axle += 2)
                {
                    var wheelset = new Node3D { Position = new Vector3(0, radius, axle * (float)gear.AxleSpacing / 2) };
                    bogie.AddChild(wheelset);
                    wheelsets.Add(wheelset);
                    foreach (var side in new[] { -1f, 1f })
                    {
                        var wheel = new MeshInstance3D
                        {
                            Mesh = new CylinderMesh { TopRadius = radius, BottomRadius = radius, Height = 0.14f, Material = steel },
                            Position = new Vector3(side * 0.76f, 0, 0),
                            RotationDegrees = new Vector3(0, 0, 90),
                        };
                        wheelset.AddChild(wheel);
                        // A white bar, so the rotation can be seen.
                        Draw.Box(wheelset, new Vector3(0.02f, radius * 1.7f, 0.08f), new Vector3(side * 0.84f, 0, 0), mark);
                    }
                }
            }
        }
        BuildCab();
    }

    public Node3D LeadBody => _units[0].Body;
    /// <summary>Eye point of the driver, relative to the leading body.</summary>
    public Vector3 DriverEye => new(-0.5f, 3.2f, -(float)_train.Leader.Definition.Length / 2 + 2.4f);
    public Node3D Cab { get; private set; } = null!;

    public void ShowCab(bool inside)
    {
        Cab.Visible = inside;
        LeadBody.GetNode<Node3D>("Shell").Visible = !inside;
    }

    public void Update(double delta)
    {
        foreach (var unit in _units)
        {
            var half = unit.Vehicle.Definition.RunningGear.BogieSpacing / 2;
            var centre = _train.Position - unit.Vehicle.Offset;
            var front = Draw.ToTransform(_track.PoseAt(centre + half));
            var rear = Draw.ToTransform(_track.PoseAt(centre - half));
            unit.Bogies[0].Transform = front;
            unit.Bogies[1].Transform = rear;
            // The body rests on the two bogie pivots.
            unit.Body.Transform = new Transform3D(
                Basis.LookingAt(front.Origin - rear.Origin, Vector3.Up), (front.Origin + rear.Origin) / 2);

            var angle = (float)(unit.Vehicle.WheelSpeed * delta / (unit.Vehicle.Definition.RunningGear.WheelDiameter / 2));
            // In a turned vehicle the axles point the other way.
            foreach (var wheelset in unit.Wheelsets) wheelset.RotateX(unit.Vehicle.Turned && unit.HasModel ? angle : -angle);
        }

        var controls = _train.Controls;
        _combinedLever.RotationDegrees = new Vector3(-35 * (float)controls.CombinedLever, 0, 0);
        _brakeLever.RotationDegrees = new Vector3(controls.BrakeValve switch
        {
            BrakeValvePosition.Release => -30,
            BrakeValvePosition.Service => 10 + 25 * (float)controls.ServiceBrake,
            BrakeValvePosition.Emergency => 50,
            _ => 0,
        }, 0, 0);
        _directLever.RotationDegrees = new Vector3(35 * (float)controls.DirectBrake, 0, 0);
        _cabSpeed.Text = $"{Math.Abs(_train.Speed) * 3.6:0} km/h";
    }

    /// <summary>A box with the bands and the writing of the livery, and dark glass where the windows are.</summary>
    private static void AddShell(Node3D shell, float length, Cabs cabs, VehicleKind kind, Paint paint)
    {
        const float width = 2.9f, floor = 1.3f, eaves = 3.7f, roof = 4.1f;
        // Every layer stands out a little more than the one before, so that they do not flicker.
        void Layer(float from, float to, float thickness, Material material, float share = 1) =>
            Draw.Box(shell, new Vector3(width + thickness, to - from, length * share + thickness), new Vector3(0, (from + to) / 2, 0), material);

        Layer(floor, eaves, 0, Draw.Material(Color.FromHtml(paint.Body), 0.4f));
        Draw.Box(shell, new Vector3(width - 0.3f, roof - eaves, length - 0.3f), new Vector3(0, (eaves + roof) / 2, 0), Draw.Material(Color.FromHtml(paint.Roof)));
        for (var i = 0; i < paint.Bands.Length; i++)
        {
            var (from, to) = (Math.Clamp((float)paint.Bands[i].From, floor, eaves), Math.Clamp((float)paint.Bands[i].To, floor, eaves));
            if (to > from) Layer(from, to, 0.02f + 0.01f * i, Draw.Material(Color.FromHtml(paint.Bands[i].Colour), 0.4f));
        }
        var glass = Draw.Material(new Color(0.06f, 0.08f, 0.1f), 0.1f);
        if (kind == VehicleKind.Coach) Draw.Box(shell, new Vector3(width + 0.3f, 0.95f, length - 5), new Vector3(0, 2.75f, 0), glass);
        foreach (var end in cabs switch { Cabs.Both => new[] { -1f, 1f }, Cabs.Front => [-1f], _ => [] })
            Draw.Box(shell, new Vector3(2.4f, 0.95f, 0.05f), new Vector3(0, 2.9f, end * (length / 2 + 0.15f)), glass);
        if (paint.Text.Length == 0) return;
        foreach (var side in new[] { -1f, 1f })
            shell.AddChild(new Label3D
            {
                Text = paint.Text,
                Modulate = Color.FromHtml(paint.TextColour),
                OutlineSize = 0,
                FontSize = 96,
                PixelSize = kind == VehicleKind.Coach ? 0.005f : 0.01f,
                Position = new Vector3(side * (width / 2 + 0.18f), kind == VehicleKind.Coach ? 1.75f : 2.3f, 0),
                RotationDegrees = new Vector3(0, side * 90, 0),
                DoubleSided = false,
            });
    }

    private static void AddPantograph(Node3D shell, float length, Material steel)
    {
        const float roof = 4.1f, wire = (float)Catenary.ContactHeight;
        var z = length / 2 - 4;
        foreach (var (from, to) in new[]
                 {
                     (new Vector3(0, roof, z), new Vector3(0, (roof + wire) / 2, z + 0.9f)),
                     (new Vector3(0, (roof + wire) / 2, z + 0.9f), new Vector3(0, wire - 0.05f, z)),
                     (new Vector3(-0.8f, wire - 0.04f, z), new Vector3(0.8f, wire - 0.04f, z)),
                 })
            shell.AddChild(new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = Vector3.One, Material = steel },
                Transform = CatenaryView.Between(from, to, 0.07f),
            });
    }

    private void BuildCab()
    {
        Cab = new Node3D { Visible = false, Position = new Vector3(0, 0, DriverEye.Z) };
        LeadBody.AddChild(Cab);
        var dark = Draw.Material(new Color(0.16f, 0.17f, 0.18f));
        var grey = Draw.Material(new Color(0.42f, 0.44f, 0.45f));

        Draw.Box(Cab, new Vector3(2.8f, 0.1f, 2.6f), new Vector3(0, 1.4f, 0.2f), dark);       // floor
        Draw.Box(Cab, new Vector3(2.8f, 0.9f, 0.5f), new Vector3(0, 2.05f, -0.95f), grey);    // desk
        Draw.Box(Cab, new Vector3(2.8f, 0.15f, 1.4f), new Vector3(0, 4.05f, -0.5f), dark);    // roof
        foreach (var x in new[] { -1.4f, 0.15f, 1.4f })                                       // window pillars
            Draw.Box(Cab, new Vector3(0.1f, 1.6f, 0.1f), new Vector3(x, 3.25f, -1.2f), dark);

        Draw.Box(Cab, new Vector3(0.45f, 0.28f, 0.05f), new Vector3(-0.5f, 2.66f, -1.05f), dark); // display
        _cabSpeed = new Label3D { PixelSize = 0.0018f, FontSize = 48, Position = new Vector3(-0.5f, 2.66f, -1.02f) };
        Cab.AddChild(_cabSpeed);

        Node3D Lever(float x, Color knob)
        {
            var pivot = new Node3D { Position = new Vector3(x, 2.45f, -0.8f) };
            Cab.AddChild(pivot);
            Draw.Box(pivot, new Vector3(0.04f, 0.22f, 0.04f), new Vector3(0, 0.11f, 0), dark);
            Draw.Box(pivot, new Vector3(0.1f, 0.06f, 0.08f), new Vector3(0, 0.23f, 0), Draw.Material(knob));
            return pivot;
        }
        _directLever = Lever(-1.15f, Colors.Orange);
        _brakeLever = Lever(-0.95f, Colors.Red);
        _combinedLever = Lever(-0.05f, Colors.White);
    }
}
