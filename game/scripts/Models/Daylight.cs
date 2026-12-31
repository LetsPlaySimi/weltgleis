using System;
using Godot;
using Weltgleis.Core.Looks;

namespace Weltgleis.Game.Models;

/// <summary>
/// Sky and sun. Either a photographed sky that metal and glass can mirror, with the sun in the place where the picture has it, or an
/// even blue one. The newer effects of the light are added on top.
/// </summary>
internal static class Daylight
{
    /// <summary>A photographed sky and the light that belongs to it. The numbers were chosen by eye, so that all skies are about equally bright.</summary>
    /// <param name="Energy">Of the picture. Those of Poly Haven are not all exposed in the same way.</param>
    /// <param name="Angle">Degrees that the sun covers. Behind haze and clouds it is larger, and its shadows are softer.</param>
    private sealed record Photo(string File, Color Sun, float SunEnergy, float Energy, float Ambient, float Exposure, float Angle, float Fog);

    private static Photo Of(SkyPicture sky) => sky switch
    {
        SkyPicture.Sharp => new("sky_4k", new(1, 0.95f, 0.87f), 2.7f, 1, 0.85f, 0.95f, 0.5f, 0.00025f),
        SkyPicture.Clear => new("clear_4k", new(1, 0.93f, 0.82f), 3.0f, 1, 0.9f, 0.9f, 0.5f, 0.0002f),
        SkyPicture.Evening => new("evening_4k", new(1, 0.7f, 0.42f), 2.4f, 1, 1.0f, 1.05f, 0.7f, 0.00035f),
        SkyPicture.Overcast => new("overcast_4k", new(0.93f, 0.96f, 1), 0.55f, 1, 1.1f, 1.05f, 12, 0.0005f),
        _ => new("sky", new(1, 0.95f, 0.87f), 2.7f, 1, 0.85f, 0.95f, 0.5f, 0.00025f),
    };

    public static void Add(Node3D parent)
    {
        var settings = Graphics.Current;
        var (environment, sun, towards) = settings.Light ? Photographed(Of(settings.Sky)) : Plain();
        (environment.SsaoEnabled, environment.SsaoRadius, environment.SsaoIntensity) = (settings.AmbientOcclusion, 0.7f, 1.6f);
        var world = new WorldEnvironment { Environment = environment };
        parent.AddChild(world);
        sun.ShadowEnabled = settings.Shadows != ShadowQuality.Off;
        // Fewer splits are drawn faster. The more pixels the shadow map has, the further it can reach.
        if (settings.Shadows == ShadowQuality.Low) (sun.DirectionalShadowMode, sun.DirectionalShadowMaxDistance) = (DirectionalLight3D.ShadowMode.Parallel2Splits, 120);
        if (settings.Shadows == ShadowQuality.High) sun.DirectionalShadowMaxDistance = 350;
        AddEffects(settings, environment, sun);
        if (MotionBlur.Of(settings) is { } blur)
        {
            world.Compositor = new Compositor { CompositorEffects = [blur] };
            world.TreeExiting += blur.Release;
            world.AddChild(blur.Clock());
        }
        parent.AddChild(sun);
        sun.LookAtFromPosition(towards, Vector3.Zero);
        if (Graphics.MirrorsWater) parent.AddChild(new WaterMirror(environment, sun));
    }

    /// <summary>What was not there in the older levels. Without any of it nothing is touched.</summary>
    private static void AddEffects(GraphicsSettings settings, Godot.Environment environment, DirectionalLight3D sun)
    {
        if (settings.FineShade != FineShade.Off)
        {
            // The wide radius darkens below platforms, under trains and between trees, the detail keeps the narrow gaps.
            (environment.SsaoEnabled, environment.SsaoRadius, environment.SsaoIntensity, environment.SsaoPower, environment.SsaoDetail) = (true, 1.4f, 3.6f, 1.5f, 0.6f);
            environment.SsaoLightAffect = 0.3f;
            (environment.SsilEnabled, environment.SsilRadius, environment.SsilIntensity) = (settings.FineShade == FineShade.Bounce && Graphics.HasForwardPlus, 5, 1.2f);
        }
        if (settings.SoftShadows != EffectQuality.Off && settings.Shadows != ShadowQuality.Off)
        {
            // The real sun covers half a degree. Seen through a little haze it is wider, and only then the eye notices the difference.
            sun.LightAngularDistance = Math.Max(sun.LightAngularDistance, 1.8f);
            sun.ShadowBlur = 1.2f;
        }
        if (settings.VolumetricLight != EffectQuality.Off && Graphics.HasForwardPlus)
        {
            var high = settings.VolumetricLight == EffectQuality.High;
            environment.VolumetricFogEnabled = true;
            environment.VolumetricFogDensity = high ? 0.00045f : 0.0004f;
            environment.VolumetricFogAlbedo = new Color(0.95f, 0.97f, 1);
            // Haze throws most of the light forwards, so the rays are seen when looking towards the sun.
            environment.VolumetricFogAnisotropy = 0.7f;
            environment.VolumetricFogLength = high ? 260 : 160;
            environment.VolumetricFogDetailSpread = 2;
            environment.VolumetricFogAmbientInject = 0;
            environment.VolumetricFogSkyAffect = 0;
            sun.LightVolumetricFogEnergy = 4;
        }
        if (settings.Reflections == Reflections.Everything && Graphics.HasForwardPlus)
            (environment.SsrEnabled, environment.SsrMaxSteps, environment.SsrFadeIn, environment.SsrFadeOut, environment.SsrDepthTolerance) = (true, 64, 0.15f, 2, 0.3f);
        if (settings.Colours != ColourLook.Neutral)
            (environment.AdjustmentEnabled, environment.AdjustmentColorCorrection) = (true, Cube(settings.Colours));
    }

    private static ImageTexture3D Cube(ColourLook look)
    {
        var slices = new Godot.Collections.Array<Image>();
        foreach (var slice in ColourGrade.Cube(look)) slices.Add(Image.CreateFromData(ColourGrade.Size, ColourGrade.Size, false, Image.Format.Rgb8, slice));
        var cube = new ImageTexture3D();
        cube.Create(Image.Format.Rgb8, ColourGrade.Size, ColourGrade.Size, ColourGrade.Size, false, slices);
        return cube;
    }

    private static (Godot.Environment, DirectionalLight3D, Vector3) Photographed(Photo photo)
    {
        var panorama = GD.Load<Texture2D>($"res://assets/sky/{photo.File}.hdr");
        return (new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Sky,
            BackgroundEnergyMultiplier = photo.Energy,
            Sky = new Sky { SkyMaterial = new PanoramaSkyMaterial { Panorama = panorama }, RadianceSize = Sky.RadianceSizeEnum.Size256 },
            AmbientLightSource = Godot.Environment.AmbientSource.Sky,
            AmbientLightEnergy = photo.Ambient,
            TonemapMode = Godot.Environment.ToneMapper.Agx,
            TonemapExposure = photo.Exposure,
            FogEnabled = true,
            FogDensity = photo.Fog,
            FogAerialPerspective = 0.8f,
            FogSkyAffect = 0,
        }, new DirectionalLight3D
        {
            LightColor = photo.Sun,
            LightEnergy = photo.SunEnergy,
            LightAngularDistance = photo.Angle,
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
