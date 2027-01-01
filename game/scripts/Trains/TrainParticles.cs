using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Weltgleis.Core.Looks;
using Weltgleis.Core.Network;
using Weltgleis.Core.Simulation;

namespace Weltgleis.Game.Trains;

/// <summary>
/// Smoke, hot air, brake dust, sparks and what the wake of a train whirls up. How much there is follows from the simulation, see
/// <see cref="TrainEffects"/>, <see cref="EngineExhaust"/> and <see cref="PantographArcs"/>. There is one particle system for each kind and
/// not for each vehicle, so a long train costs hardly more than a short one. The particles have the coordinates of the route and stay in
/// their place when the world is moved back to the origin.
/// </summary>
internal sealed partial class TrainParticles : Node3D
{
    /// <summary>Where one vehicle is now: its body and its bogies, in the coordinates of the route.</summary>
    /// <param name="Exhaust">Where smoke leaves it, and where its pantograph touches the wire, on the vehicle.</param>
    public readonly record struct Place(Vehicle Vehicle, Transform3D Body, Transform3D Front, Transform3D Rear, Vector3 Exhaust, Vector3 Contact);

    private const int Most = 48; // places, as in emitter.gdshader

    /// <summary>What one vehicle gives off now.</summary>
    private readonly record struct Given(Place Place, TrainEffects Effects, double Soot, double Arc);

    private sealed record Kind(GpuParticles3D Node, ShaderMaterial Emitter, Func<Given, IEnumerable<(Vector3 At, double Strength)>> From);

    private readonly TrainSimulation _train;
    private readonly RouteLine _route;
    private readonly Func<IEnumerable<Place>> _places;
    private readonly List<Kind> _kinds = [];
    // For each vehicle from front to rear, null where there is no such thing.
    private readonly EngineExhaust?[] _engines;
    private readonly PantographArcs?[] _arcs;
    private readonly HeatHaze?[] _hazes;
    private readonly float _share;
    private const float FlashEnergy = 14;
    private static readonly Vector3 Wind = new(0.8f, 0, 0.5f); // m/s, as in emitter.gdshader
    private readonly OmniLight3D _flash = new() { LightColor = new Color(0.72f, 0.85f, 1), OmniRange = 16, ShadowEnabled = false, Visible = false };
    private readonly MeshInstance3D _glow = new() { CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };

    /// <param name="places">The vehicles from front to rear.</param>
    public TrainParticles(TrainSimulation train, RouteLine route, Func<IEnumerable<Place>> places, EffectQuality quality)
    {
        (_train, _route, _places) = (train, route, places);
        _share = quality == EffectQuality.High ? 1 : 0.4f;

        _engines = [.. train.Vehicles.Select(v => v.Definition.Drive is { NeedsCatenary: false } ? new EngineExhaust() : null)];
        _arcs = [.. train.Vehicles.Select(v => v.Definition.Drive is { NeedsCatenary: true } ? new PantographArcs(new Random()) : null)];
        _hazes = [.. _engines.Select(e => e is not null && Graphics.HasForwardPlus ? new HeatHaze() : null)];
        foreach (var haze in _hazes) if (haze is not null) AddChild(haze);

        // The numbers were chosen by eye.
        Add("puff", 260, 2.2, new Color(0.045f, 0.043f, 0.042f, 0.5f), g => [(g.Place.Body * g.Place.Exhaust, g.Soot)],
            ("dragged", 0.35f), ("push", new Vector3(0, 5, 0)), ("scattered", 0.5f), ("room", new Vector3(0.12f, 0.05f, 0.25f)), ("size", 0.45f), ("growth", 1.1f), ("drag", 1.3f), ("gravity", -0.5f));
        Add("puff", 420, 2.6, new Color(0.5f, 0.4f, 0.32f, 0.6f), g => Wheels(g.Place, 0.35f).Select(w => (w, g.Effects.BrakeDust)),
            ("dragged", 0.45f), ("push", new Vector3(0, 0.3f, 0)), ("scattered", 0.6f), ("room", new Vector3(0.15f, 0.15f, 0.6f)), ("size", 0.35f), ("growth", 0.7f), ("drag", 2.2f));
        // Only the last vehicle and those in the middle of a fast train have air behind them that is torn along.
        Add("puff", 380, 3.2, new Color(0.76f, 0.7f, 0.6f, 0.5f), g => Wake(g.Place, g.Effects.Wake),
            ("dragged", 0.4f), ("push", new Vector3(0, 0.9f, 0)), ("scattered", 1.2f), ("room", new Vector3(1.9f, 0.1f, 6)), ("size", 0.7f), ("growth", 1.3f), ("drag", 1.4f));
        Add("leaf", 420, 4, null, g => Wake(g.Place, g.Effects.Wake),
            ("dragged", 0.45f), ("push", new Vector3(0, 2.4f, 0)), ("scattered", 1.8f), ("room", new Vector3(2.4f, 0.1f, 8)), ("size", 0.09f), ("growth", 0f), ("drag", 1.1f), ("gravity", 2.2f), ("tumbles", true), ("ground", 0.15f));
        Add("spark", 500, 0.55, new Color(1, 0.62f, 0.28f), g => Wheels(g.Place, 0.05f, 0.82f).Select(w => (w, g.Effects.WheelSparks)),
            ("dragged", 0.35f), ("push", new Vector3(0, 2.2f, 0)), ("scattered", 1.3f), ("room", new Vector3(0.02f, 0.01f, 0.05f)), ("size", 0.05f), ("growth", 0f), ("drag", 0.8f), ("gravity", 9.8f), ("stretched", true));
        Add("spark", 160, 0.35, new Color(0.72f, 0.85f, 1), g => [(g.Place.Body * g.Place.Contact, g.Arc)],
            ("dragged", 0.6f), ("push", new Vector3(0, -0.4f, 0)), ("scattered", 2.2f), ("room", new Vector3(0.45f, 0.01f, 0.05f)), ("size", 0.03f), ("growth", 0f), ("drag", 0.8f), ("gravity", 9.8f), ("stretched", true));
        _glow.Mesh = new QuadMesh
        {
            Size = Vector2.One,
            Material = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled,
                BillboardKeepScale = true,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                BlendMode = BaseMaterial3D.BlendModeEnum.Add,
                AlbedoColor = new Color(6, 7.5f, 9),
                AlbedoTexture = new GradientTexture2D
                {
                    Gradient = new Gradient { Offsets = [0, 0.12f, 0.3f, 1], Colors = [Colors.White, Colors.White, new Color(0.1f, 0.13f, 0.2f), Colors.Black] },
                    Fill = GradientTexture2D.FillEnum.Radial,
                    FillFrom = new Vector2(0.5f, 0.5f),
                    FillTo = new Vector2(1, 0.5f),
                },
            },
        };
        _flash.AddChild(_glow);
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

    private void Add(string shader, int amount, double lifetime, Color? tint, Func<Given, IEnumerable<(Vector3, double)>> from, params (string Name, Variant Value)[] numbers)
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

    /// <summary>An arc is a small bright spot that lights up what is around it.</summary>
    private void Flash(IReadOnlyList<Given> vehicles)
    {
        var brightest = vehicles.MaxBy(v => v.Arc);
        _flash.Visible = brightest.Arc > 0;
        if (!_flash.Visible) return;
        _flash.Position = brightest.Place.Body * (brightest.Place.Contact - new Vector3(0, 0.05f, 0));
        _flash.LightEnergy = FlashEnergy * (float)brightest.Arc;
        _glow.Scale = Vector3.One * (0.15f + 0.85f * (float)brightest.Arc);
    }

    private Given Look(Place place, int index, double delta, bool running)
    {
        var (vehicle, speed) = (place.Vehicle, _train.Speed);
        _engines[index]?.Advance(delta, running, TrainEffects.LoadOf(vehicle, speed));
        _arcs[index]?.Advance(delta, speed, TrainEffects.WirePowerOf(vehicle, speed), _route.IsElectrifiedAt(_train.Position - vehicle.Offset),
            follows: _arcs.Take(index).Any(a => a is not null));
        return new(place, TrainEffects.Of(vehicle, speed), _engines[index]?.Soot ?? 0, _arcs[index]?.Strength ?? 0);
    }

    /// <summary>After the train has moved.</summary>
    /// <param name="delta">s since the last picture.</param>
    /// <param name="inCab">Whether the eye is in a cab. From there no hot air is shown, so that nothing of the cab can shimmer.</param>
    public void Update(double delta, bool inCab)
    {
        var running = _train.Controls.Key == DriverKey.On;
        var vehicles = _places().Select((p, i) => Look(p, i, delta, running)).ToList();
        if (vehicles.Count == 0) return;
        var lead = vehicles[0].Place.Body;
        var speed = -lead.Basis.Z * (float)_train.Speed;
        var around = new Aabb(lead.Origin, Vector3.Zero).Expand(vehicles[^1].Place.Body.Origin).Grow(60 + 4 * Math.Abs((float)_train.Speed));
        foreach (var kind in _kinds)
        {
            // A strong place counts more than a weak one where there are too many of them.
            var places = vehicles.SelectMany(v => kind.From(v)).Where(p => p.Strength > 0.01).OrderByDescending(p => p.Strength).Take(Most)
                .Select(p => new Vector4(p.At.X, p.At.Y, p.At.Z, (float)p.Strength)).ToArray();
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
        Flash(vehicles);
        for (var i = 0; i < vehicles.Count; i++)
        {
            if (_hazes[i] is not { } haze) continue;
            haze.Update(delta, vehicles[i].Place.Body * vehicles[i].Place.Exhaust, inCab ? 0 : _engines[i]!.Heat, speed, Wind);
        }
    }
}
