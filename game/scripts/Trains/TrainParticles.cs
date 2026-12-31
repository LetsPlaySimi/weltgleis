using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Weltgleis.Core.Looks;
using Weltgleis.Core.Network;
using Weltgleis.Core.Simulation;

namespace Weltgleis.Game.Trains;

/// <summary>
/// Smoke, brake dust, sparks and what the wake of a train whirls up. How much there is follows from the simulation, see
/// <see cref="TrainEffects"/>. There is one particle system for each kind and not for each vehicle, so a long train costs hardly more than a
/// short one. The particles have the coordinates of the route and stay in their place when the world is moved back to the origin.
/// </summary>
internal sealed partial class TrainParticles : Node3D
{
    /// <summary>Where one vehicle is now: its body and its bogies, in the coordinates of the route.</summary>
    /// <param name="Exhaust">Where smoke leaves it, and where its pantograph touches the wire, on the vehicle.</param>
    public readonly record struct Place(Vehicle Vehicle, Transform3D Body, Transform3D Front, Transform3D Rear, Vector3 Exhaust, Vector3 Contact);

    private const int Most = 48; // places, as in emitter.gdshader

    private sealed record Kind(GpuParticles3D Node, ShaderMaterial Emitter, Func<Place, TrainEffects, IEnumerable<(Vector3 At, double Strength)>> From);

    private readonly TrainSimulation _train;
    private readonly RouteLine _route;
    private readonly Func<IEnumerable<Place>> _places;
    private readonly List<Kind> _kinds = [];
    private readonly Random _random = new();
    private readonly float _share;
    private readonly OmniLight3D _flash = new() { LightColor = new Color(0.72f, 0.85f, 1), LightEnergy = 14, OmniRange = 16, ShadowEnabled = false, Visible = false };
    private double _arc; // s that the arc at the wire still burns

    /// <param name="places">The vehicles from front to rear.</param>
    public TrainParticles(TrainSimulation train, RouteLine route, Func<IEnumerable<Place>> places, EffectQuality quality)
    {
        (_train, _route, _places) = (train, route, places);
        _share = quality == EffectQuality.High ? 1 : 0.4f;

        // The numbers were chosen by eye.
        Add("puff", 260, 4.5, new Color(0.045f, 0.043f, 0.042f, 0.5f), (p, e) => [(p.Body * p.Exhaust, e.Exhaust)],
            ("dragged", 0.35f), ("push", new Vector3(0, 5, 0)), ("scattered", 0.5f), ("room", new Vector3(0.12f, 0.05f, 0.25f)), ("size", 0.45f), ("growth", 1.1f), ("drag", 1.3f), ("gravity", -0.5f));
        Add("puff", 420, 2.6, new Color(0.5f, 0.4f, 0.32f, 0.6f), (p, e) => Wheels(p, 0.35f).Select(w => (w, e.BrakeDust)),
            ("dragged", 0.45f), ("push", new Vector3(0, 0.3f, 0)), ("scattered", 0.6f), ("room", new Vector3(0.15f, 0.15f, 0.6f)), ("size", 0.35f), ("growth", 0.7f), ("drag", 2.2f));
        // Only the last vehicle and those in the middle of a fast train have air behind them that is torn along.
        Add("puff", 380, 3.2, new Color(0.76f, 0.7f, 0.6f, 0.5f), (p, e) => Wake(p, e.Wake),
            ("dragged", 0.4f), ("push", new Vector3(0, 0.9f, 0)), ("scattered", 1.2f), ("room", new Vector3(1.9f, 0.1f, 6)), ("size", 0.7f), ("growth", 1.3f), ("drag", 1.4f));
        Add("leaf", 420, 4, null, (p, e) => Wake(p, e.Wake),
            ("dragged", 0.45f), ("push", new Vector3(0, 2.4f, 0)), ("scattered", 1.8f), ("room", new Vector3(2.4f, 0.1f, 8)), ("size", 0.09f), ("growth", 0f), ("drag", 1.1f), ("gravity", 2.2f), ("tumbles", true), ("ground", 0.15f));
        Add("spark", 500, 0.55, new Color(1, 0.62f, 0.28f), (p, e) => Wheels(p, 0.05f, 0.82f).Select(w => (w, e.WheelSparks)),
            ("dragged", 0.35f), ("push", new Vector3(0, 2.2f, 0)), ("scattered", 1.3f), ("room", new Vector3(0.02f, 0.01f, 0.05f)), ("size", 0.05f), ("growth", 0f), ("drag", 0.8f), ("gravity", 9.8f), ("stretched", true));
        Add("spark", 600, 0.35, new Color(0.72f, 0.85f, 1), (p, e) => [(p.Body * p.Contact, e.ContactSparks)],
            ("dragged", 0.6f), ("push", new Vector3(0, -0.4f, 0)), ("scattered", 2.2f), ("room", new Vector3(0.45f, 0.01f, 0.05f)), ("size", 0.03f), ("growth", 0f), ("drag", 0.8f), ("gravity", 9.8f), ("stretched", true));
        AddChild(_flash);
    }

    /// <summary>Beside the four wheels of each bogie at a height above the rails. Both sides take turns, so that there are not too many places.</summary>
    private static IEnumerable<Vector3> Wheels(Place place, float height, float aside = 0.75f)
    {
        var axle = (float)place.Vehicle.Definition.RunningGear.AxleSpacing / 2;
        yield return place.Front * new Vector3(aside, height, axle);
        yield return place.Front * new Vector3(-aside, height, axle);
        yield return place.Rear * new Vector3(aside, height, axle);
        yield return place.Rear * new Vector3(-aside, height, axle);
    }

    private IEnumerable<(Vector3 At, double Strength)> Wake(Place place, double strength)
    {
        var last = ReferenceEquals(place.Vehicle, _train.Vehicles[^1]);
        yield return (place.Rear * new Vector3(0, -0.1f, last ? 4 : 0), strength * (last ? 1 : 0.3));
    }

    private void Add(string shader, int amount, double lifetime, Color? tint, Func<Place, TrainEffects, IEnumerable<(Vector3, double)>> from, params (string Name, Variant Value)[] numbers)
    {
        var emitter = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/emitter.gdshader") };
        foreach (var (name, value) in numbers) emitter.SetShaderParameter(name, value);
        var look = new ShaderMaterial { Shader = GD.Load<Shader>($"res://shaders/{shader}.gdshader") };
        if (tint is { } colour) look.SetShaderParameter("tint", colour);
        if (shader == "puff") look.SetShaderParameter("noise", GD.Load<Texture2D>("res://assets/materials/noise.png"));
        var node = new GpuParticles3D
        {
            Amount = Math.Max(1, (int)(amount * _share)),
            Lifetime = lifetime,
            LocalCoords = true,
            Emitting = false,
            FixedFps = 0,
            Interpolate = false,
            ProcessMaterial = emitter,
            DrawPass1 = new QuadMesh { Size = Vector2.One, Material = look },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(node);
        _kinds.Add(new(node, emitter, from));
    }

    /// <summary>An arc burns only now and then and very briefly, where the wire is uneven. It lights up what is around it.</summary>
    private Vector4[] Arc(Vector4[] places)
    {
        var delta = GetProcessDeltaTime();
        _arc = Math.Max(0, _arc - delta);
        // About once in a second and a half, for 0.04 to 0.14 s.
        if (_arc <= 0 && _random.NextDouble() < delta / 1.5) _arc = 0.04 + 0.1 * _random.NextDouble();
        _flash.Visible = _arc > 0 && places.Length > 0;
        if (!_flash.Visible) return [];
        _flash.Position = new Vector3(places[0].X, places[0].Y - 0.1f, places[0].Z);
        return places;
    }

    /// <summary>After the train has moved.</summary>
    public void Update()
    {
        var running = _train.Controls.Key == DriverKey.On;
        var vehicles = _places().Select(p => (Place: p, Effects: TrainEffects.Of(p.Vehicle, _train.Speed, _route.IsElectrifiedAt(_train.Position - p.Vehicle.Offset), running))).ToList();
        if (vehicles.Count == 0) return;
        var lead = vehicles[0].Place.Body;
        var speed = -lead.Basis.Z * (float)_train.Speed;
        var around = new Aabb(lead.Origin, Vector3.Zero).Expand(vehicles[^1].Place.Body.Origin).Grow(60 + 4 * Math.Abs((float)_train.Speed));
        foreach (var kind in _kinds)
        {
            // A strong place counts more than a weak one where there are too many of them.
            var places = vehicles.SelectMany(v => kind.From(v.Place, v.Effects)).Where(p => p.Strength > 0.01).OrderByDescending(p => p.Strength).Take(Most)
                .Select(p => new Vector4(p.At.X, p.At.Y, p.At.Z, (float)p.Strength)).ToArray();
            if (kind == _kinds[^1]) places = Arc(places);
            kind.Emitter.SetShaderParameter("count", places.Length);
            // It goes on for a while so that what is in the air can fade.
            if (places.Length > 0)
            {
                Array.Resize(ref places, Most);
                kind.Emitter.SetShaderParameter("places", places);
                kind.Emitter.SetShaderParameter("train", speed);
                kind.Node.Emitting = true;
            }
            kind.Node.VisibilityAabb = around;
        }
    }
}
