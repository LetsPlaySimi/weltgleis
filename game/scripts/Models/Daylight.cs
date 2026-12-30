using System;
using Godot;
using Weltgleis.Core.Looks;

namespace Weltgleis.Game.Models;

/// <summary>
/// Sky and sun. Either a photographed sky that metal and glass can mirror, with the sun in the place where the picture has it, or an
/// even blue one.
/// </summary>
internal static class Daylight
{
    public static void Add(Node3D parent)
    {
        var settings = Graphics.Current;
        var (environment, sun, towards) = settings.Light ? Photographed() : Plain();
        (environment.SsaoEnabled, environment.SsaoRadius, environment.SsaoIntensity) = (settings.AmbientOcclusion, 0.7f, 1.6f);
        parent.AddChild(new WorldEnvironment { Environment = environment });
        sun.ShadowEnabled = settings.Shadows != ShadowQuality.Off;
        // Fewer splits are drawn faster. The more pixels the shadow map has, the further it can reach.
        if (settings.Shadows == ShadowQuality.Low) (sun.DirectionalShadowMode, sun.DirectionalShadowMaxDistance) = (DirectionalLight3D.ShadowMode.Parallel2Splits, 120);
        if (settings.Shadows == ShadowQuality.High) sun.DirectionalShadowMaxDistance = 350;
        parent.AddChild(sun);
        sun.LookAtFromPosition(towards, Vector3.Zero);
    }

    private static (Godot.Environment, DirectionalLight3D, Vector3) Photographed()
    {
        var panorama = GD.Load<Texture2D>("res://assets/sky/sky.hdr");
        return (new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Sky,
            Sky = new Sky { SkyMaterial = new PanoramaSkyMaterial { Panorama = panorama }, RadianceSize = Sky.RadianceSizeEnum.Size256 },
            AmbientLightSource = Godot.Environment.AmbientSource.Sky,
            AmbientLightEnergy = 0.85f,
            TonemapMode = Godot.Environment.ToneMapper.Agx,
            TonemapExposure = 0.95f,
            FogEnabled = true,
            FogDensity = 0.00025f,
            FogAerialPerspective = 0.8f,
            FogSkyAffect = 0,
        }, new DirectionalLight3D
        {
            LightColor = new Color(1, 0.95f, 0.87f),
            LightEnergy = 2.7f,
            LightAngularDistance = 0.5f,
            DirectionalShadowMaxDistance = 220,
            DirectionalShadowSplit1 = 0.05f,
            DirectionalShadowSplit2 = 0.15f,
            DirectionalShadowSplit3 = 0.42f,
            DirectionalShadowBlendSplits = true,
            SkyMode = DirectionalLight3D.SkyModeEnum.LightOnly,
        }, TowardsSun(panorama.GetImage()));
    }

    private static (Godot.Environment, DirectionalLight3D, Vector3) Plain() => (new Godot.Environment
    {
        BackgroundMode = Godot.Environment.BGMode.Sky,
        Sky = new Sky { SkyMaterial = new ProceduralSkyMaterial() },
        TonemapMode = Godot.Environment.ToneMapper.Filmic,
        FogEnabled = true,
        FogDensity = 0.00025f,
        FogLightColor = new Color(0.66f, 0.68f, 0.72f),
        FogSkyAffect = 0,
    }, new DirectionalLight3D { DirectionalShadowMaxDistance = 300 }, Basis.FromEuler(new Vector3(Mathf.DegToRad(-50), Mathf.DegToRad(35), 0)).Z);

    /// <summary>Where the brightest spot of the picture is.</summary>
    private static Vector3 TowardsSun(Image image)
    {
        if (image.IsCompressed()) image.Decompress();
        var (best, bestX, bestY) = (0f, 0, 0);
        for (var y = 0; y < image.GetHeight() / 2; y += 2)
            for (var x = 0; x < image.GetWidth(); x += 2)
                if (image.GetPixel(x, y).Luminance is var light && light > best) (best, bestX, bestY) = (light, x, y);
        var (azimuth, polar) = ((bestX / (float)image.GetWidth() - 0.5f) * Mathf.Tau, bestY / (float)image.GetHeight() * Mathf.Pi);
        return new Vector3(Mathf.Sin(polar) * Mathf.Sin(azimuth), Mathf.Cos(polar), -Mathf.Sin(polar) * Mathf.Cos(azimuth));
    }
}
