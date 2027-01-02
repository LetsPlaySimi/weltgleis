using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using Weltgleis.Core.Cabin;
using Weltgleis.Core.Looks;
using Weltgleis.Core.Network;
using Weltgleis.Core.Simulation;
using Weltgleis.Core.Timetables;
using Weltgleis.Core.Track;
using Weltgleis.Core.Variables;
using Weltgleis.Core.Vehicles;
using Weltgleis.Game.Cabin;
using Weltgleis.Game.Trains;
using Weltgleis.Geo.Trains;

namespace Weltgleis.Game;

/// <summary>The models of the vehicles, or boxes on bogies in their colours, and the cab of the leading vehicle.</summary>
public partial class TrainView : Node3D
{
    private sealed record Unit(Vehicle Vehicle, Node3D Body, Node3D[] Bogies, List<Node3D> Wheelsets, bool HasModel, Vector3 Contact)
    {
        /// <summary>What the vehicle fills, seen from its body.</summary>
        public Aabb Hull { get; set; }
    }

    private readonly TrainSimulation _train;
    private readonly ILine _track;
    private readonly List<Unit> _units = [];
    private readonly SignView _signs;
    private CabView _cab = null!;
    private Node3D? _plainCab;
    private bool _hasOwnCab;

    /// <param name="carriages">The vehicles of the train in the same order.</param>
    /// <param name="models">Has to be prepared for them.</param>
    /// <param name="registry">For the cab, which adds variables of its own.</param>
    public TrainView(TrainSimulation train, ILine track, IReadOnlyList<Carriage> carriages, VehicleModels models, VariableRegistry registry)
    {
        _train = train;
        _track = track;
        var steel = Draw.Material(new Color(0.12f, 0.12f, 0.13f), 0.5f);
        var mark = Draw.Material(new Color(0.9f, 0.9f, 0.9f));

        AddChild(_signs = new SignView(registry));
        Node3D? leadModel = null;
        var coats = new List<Action>();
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
            if (i == 0) leadModel = parts?.Body;
            if (parts is not null)
            {
                shell.AddChild(parts.Body);
                _signs.Light(parts.Body, carriage, i, train.Vehicles.Count);
            }
            else AddShell(shell, length, vehicle.Definition.Cabs, carriage.Vehicle.Info.Kind, carriage.Livery.Info.Paint ?? new() { Body = "#9aa0a5", Roof = "#7d8387" });
            if (parts is null && vehicle.Definition.Drive is { NeedsCatenary: true }) AddPantograph(shell, length, steel);
            var unit = new Unit(vehicle, body, bogies, wheelsets, parts?.Bogies is not null,
                new Vector3(0, (float)Catenary.ContactHeight, (float)(parts is null ? length / 2 - 4 : parts.Form.Contact ?? 0) * (vehicle.Turned ? -1 : 1)));
            _units.Add(unit);
            if (Graphics.Current.Wear || Graphics.Current.HasShinyPaint)
            {
                // Thrown anew for every vehicle, each time a train appears.
                var range = Chosen("--wear") ?? (Graphics.Current.Wear ? carriage.Wear : new WearRange(0, 0));
                var half = (float)gear.BogieSpacing / 2;
                var wear = VehicleWear.Throw(range, ViewTour.IsStill ? new Random(1) : Random.Shared, Chosen("--age") ?? (Chosen("--wear") is null ? carriage.Vehicle.Info.Age : null));
                var coat = new WearView.Coat(parts?.Form ?? VehicleForm.Usual, wear, new((float)vehicle.Definition.Length / 2, half), SheetMetal.Of(carriage.Vehicle.Info.Shell, wear.Age));
                coats.Add(() =>
                {
                    foreach (var part in shell.GetChildren()) if (part is Node3D node) WearView.Cover(node, node.Transform, coat);
                    for (var end = 0; end < 2; end++)
                        if (parts?.Bogies is { } loose) WearView.Cover(loose[end], new(Basis.Identity, new(0, 0, end == 0 ? -half : half)), coat);
                        else WearView.Cover(bogies[end], new(Basis.Identity, new(0, 0, end == 0 ? -half : half)), coat);
                });
            }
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
        BuildCab(carriages[0], leadModel, registry);
        // Last, because the cab takes its lamps and screens out of the model.
        foreach (var cover in coats) cover();
        foreach (var unit in _units) unit.Hull = HullOf(unit);
    }

    public Node3D LeadBody => _units[0].Body;
    /// <summary>Eye point of the driver, relative to the leading body.</summary>
    public Vector3 DriverEye => _cab.Eye is { } eye ? LeadBody.GlobalTransform.AffineInverse() * eye.GlobalPosition : new(-0.5f, 3.2f, -(float)_train.Leader.Definition.Length / 2 + 2.4f);

    /// <summary>Whether the cab has a lock for the key. Without one the train is ready from the beginning.</summary>
    public bool HasKey => _cab.HasKey;

    /// <summary>Where each vehicle is, from front to rear, for what it gives off.</summary>
    /// <remarks>No model says yet where its exhaust is, so the smoke comes out in the middle of the roof.</remarks>
    internal IEnumerable<TrainParticles.Place> Places() => _units.Select(u =>
        new TrainParticles.Place(u.Vehicle, u.Body.Transform, u.Bogies[0].Transform, u.Bogies[1].Transform, new Vector3(0, 4.25f, 0), u.Contact));

    /// <summary>How the train moves and what belongs to it, so that only the landscape is blurred.</summary>
    internal Models.MotionBlur.Ride Ride() => new(-LeadBody.GlobalBasis.Z.Normalized(), _train.Speed, [.. _units.Select(u => new Models.MotionBlur.Hull(u.Body.GlobalTransform, u.Hull))]);

    private static Aabb HullOf(Unit unit)
    {
        // In a curve a bogie stands a little askew below the body. That is a few centimetres where a train may be fast.
        var margin = new Vector3(0.1f, 0.05f, 0.1f);
        var half = (float)unit.Vehicle.Definition.RunningGear.BogieSpacing / 2;
        Aabb? hull = null;
        void Visit(Node node, Transform3D place)
        {
            if (node is MeshInstance3D { Mesh: { } mesh })
            {
                var box = place * mesh.GetAabb();
                hull = hull?.Merge(box) ?? box;
            }
            foreach (var child in node.GetChildren()) Visit(child, child is Node3D part ? place * part.Transform : place);
        }
        Visit(unit.Body, Transform3D.Identity);
        for (var end = 0; end < 2; end++) Visit(unit.Bogies[end], new(Basis.Identity, new(0, 0, end == 0 ? -half : half)));
        return hull is { } all ? new(all.Position - margin, all.Size + 2 * margin) : default;
    }

    public void ShowCab(bool inside)
    {
        _cab.Active = inside;
        if (_plainCab is not null) _plainCab.Visible = inside;
        // Only a model with a cab can be looked at from inside.
        LeadBody.GetNode<Node3D>("Shell").Visible = !inside || _hasOwnCab;
    }

    /// <param name="isCovered">Whether something lies over the whole picture.</param>
    public void Update(double delta, bool isCovered)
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

        _cab.IsCovered = isCovered;
        _cab.Update(delta);
        _signs.Update(delta);
    }

    /// <summary>A state from 0 to 1 that the command line gives all vehicles, to look at a model.</summary>
    private static WearRange? Chosen(string option) =>
        double.TryParse(Main.Option(option), CultureInfo.InvariantCulture, out var chosen) && chosen is >= 0 and <= 1 ? new WearRange(chosen, chosen) : null;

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

    /// <summary>See <see cref="CabView.PlaceTablet"/>.</summary>
    public void PlaceTablet(Journey journey, string name, Action open) => _cab.PlaceTablet(journey, name, open);

    public bool IsLeverAt(Vector2 mouse) => _cab.IsLeverAt(mouse);

    /// <summary>What a finger takes hold of in the cab, see <see cref="CabView.Take"/>.</summary>
    public Touch.IHeld? Take(Vector2 finger) => _cab.Take(finger);

    /// <summary>See <see cref="CabView.PlaceOf"/>.</summary>
    public Vector2? PlaceOf(string variable, bool press) => _cab.PlaceOf(variable, press);

    /// <summary>The cab of the model at the end that is in front, or a plain one for vehicles without.</summary>
    private void BuildCab(Carriage leader, Node3D? body, VariableRegistry registry)
    {
        var end = leader.Turned && leader.Definition.Cabs == Cabs.Both ? VehicleFiles.RearCab : VehicleFiles.FrontCab;
        if (body?.FindChild(end, recursive: true, owned: false) is Node3D parts && Library.Cab(leader) is { } definition)
        {
            _hasOwnCab = true;
            _cab = new CabView(new Cab(definition, registry), parts, Library.CabPictures(leader, definition));
        }
        else
        {
            _plainCab = PlainCab.Build();
            _plainCab.Visible = false;
            _plainCab.Transform = new Transform3D(new Basis(Vector3.Up, Mathf.Pi), new Vector3(0, 0, -(float)leader.Definition.Length / 2 + 2.4f));
            LeadBody.AddChild(_plainCab);
            _cab = new CabView(new Cab(Library.PlainCab(), registry), _plainCab, new Dictionary<string, Texture2D>());
        }
        LeadBody.AddChild(_cab);
    }
}
