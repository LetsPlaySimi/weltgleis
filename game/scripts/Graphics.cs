using System;
using System.IO;
using System.Text.Json;
using Godot;
using Weltgleis.Core.Looks;
using Weltgleis.Game.Models;

namespace Weltgleis.Game;

/// <summary>
/// The graphics settings of the player: reads and stores them, and hands them to the engine. A route takes them over when it is
/// opened. "--graphics" with the name of a level or a file replaces them for one start, and "--realism" that one setting, without storing anything.
/// </summary>
internal static class Graphics
{
    private static GraphicsSettings? _current;
    private static bool? _measuring;

    private static string FilePath => ProjectSettings.GlobalizePath("user://graphics.json");

    public static GraphicsSettings Current => _current ??= Load() is var loaded && Enum.TryParse<Realism>(Main.Option("--realism"), true, out var realism) ? loaded with { Realism = realism } : loaded;

    /// <summary>How much sooner than usual the simple models are shown, see <see cref="LodField"/>.</summary>
    public static float Coarseness => Current.ModelDetail switch { ModelDetail.Low => 2.6f, ModelDetail.Medium => 1.6f, ModelDetail.High => 1, _ => 0.8f };

    /// <summary>Whether the finest models are never loaded, not even right in front of the camera.</summary>
    public static bool SkipsFinest => Current.ModelDetail == ModelDetail.Low;

    /// <summary>Whether the engine draws in the way that most of the newer effects need. Phones and tablets, and computers without Vulkan, do not.</summary>
    public static bool HasForwardPlus => RenderingServer.GetCurrentRenderingMethod() == "forward_plus";

    /// <summary>Whether water shows a mirrored picture of what stands around it.</summary>
    public static bool MirrorsWater => Current.ReflectionsShown != Reflections.Off && HasForwardPlus;

    private static GraphicsSettings Load()
    {
        if (Main.Option("--graphics") is { } chosen)
        {
            if (Enum.TryParse<GraphicsPreset>(chosen, true, out var preset)) return GraphicsSettings.Of(preset);
            if (Read(chosen) is { } own) return own;
        }
        // The first start: a separate graphics card copes with the level "high", the ones built into a processor often do not.
        return Read(FilePath) ?? GraphicsSettings.Of(RenderingServer.GetVideoAdapterType() == RenderingDevice.DeviceType.DiscreteGpu ? GraphicsPreset.High : GraphicsPreset.Low);
    }

    private static GraphicsSettings? Read(string file)
    {
        try
        {
            return File.Exists(file) ? GraphicsSettings.FromJson(File.ReadAllText(file)) : null;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            GD.PushWarning($"Ignoring {file}: {e.Message}");
            return null;
        }
    }

    /// <summary>Stores new settings. For the main menu, while no route is open.</summary>
    public static void Change(GraphicsSettings settings, Viewport viewport)
    {
        if (settings == Current) return;
        _current = settings;
        try
        {
            File.WriteAllText(FilePath, settings.ToJson());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            GD.PushWarning($"The graphics settings could not be stored: {e.Message}");
        }
        // What was loaded for the old settings must not stay in video memory.
        Forget();
        Apply(viewport);
    }

    /// <summary>Lets go of all models and materials.</summary>
    public static void Forget()
    {
        LodKind.ForgetAll();
        TreeModel.Forget();
        Materials.Forget();
        WaterMirror.Forget();
        Collect();
    }

    /// <summary>Gives the video memory of a closed route back. The engine frees something only when the last C# object that points to it is gone.</summary>
    public static void Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }

    /// <summary>What the engine itself has to know.</summary>
    public static void Apply(Viewport viewport)
    {
        var settings = Current;
        viewport.Msaa3D = settings.AntiAliasing switch { 8 => Viewport.Msaa.Msaa8X, 4 => Viewport.Msaa.Msaa4X, 2 => Viewport.Msaa.Msaa2X, _ => Viewport.Msaa.Disabled };
        // --disable-vsync is for measuring and stays in force. The engine does not say so, but at the start nothing else switches it off.
        _measuring ??= DisplayServer.WindowGetVsyncMode() == DisplayServer.VSyncMode.Disabled;
        if (_measuring == false)
            DisplayServer.WindowSetVsyncMode(settings.VSync ? DisplayServer.VSyncMode.Enabled : DisplayServer.VSyncMode.Disabled);
        RenderingServer.DirectionalShadowAtlasSetSize(settings.Shadows switch { ShadowQuality.Low => 2048, ShadowQuality.High => 6144, _ => 4096 }, true);
        // The full quality costs more than all trees together, and the difference can hardly be seen.
        var fine = settings.Shadows == ShadowQuality.High;
        if (settings.ShadeInCorners != FineShade.Off)
        {
            // Half the pixels are enough for the light that surfaces throw at each other, but not for the narrow gaps.
            RenderingServer.EnvironmentSetSsaoQuality(RenderingServer.EnvironmentSsaoQuality.Medium, true, 0.5f, 2, 100, 400);
            RenderingServer.EnvironmentSetSsilQuality(RenderingServer.EnvironmentSsilQuality.Medium, true, 0.5f, 4, 100, 400);
        }
        else RenderingServer.EnvironmentSetSsaoQuality(fine ? RenderingServer.EnvironmentSsaoQuality.Medium : RenderingServer.EnvironmentSsaoQuality.Low, true, 0.5f, fine ? 2 : 1, 60, 200);
        // Without the newer effects these are the values with which the engine starts.
        RenderingServer.DirectionalSoftShadowFilterSetQuality(settings.SoftShadowsShown switch
        {
            EffectQuality.High => RenderingServer.ShadowQuality.SoftMedium,
            EffectQuality.Low => RenderingServer.ShadowQuality.SoftMedium,
            _ => RenderingServer.ShadowQuality.SoftLow,
        });
        var haze = settings.VolumetricLight == EffectQuality.High;
        RenderingServer.EnvironmentSetVolumetricFogVolumeSize(haze ? 96 : 64, 64);
        RenderingServer.EnvironmentSetSsrHalfSize(true);
        Materials.Halvings = settings.TextureSize switch { TextureSize.Quarter => 2, TextureSize.Half => 1, _ => 0 };
        LodField.Coarseness = Coarseness;
        ResolutionKeeper.Set(viewport, settings.Resolution == 0 ? 100 : settings.Resolution);
    }

    /// <summary>For the last level of a model, which shall reach equally far with every level of detail.</summary>
    public static float Last(float metres) => metres * Coarseness;

    /// <summary>Metres up to which something is drawn, more or less than usual as the player wants.</summary>
    public static float Seen(float metres) => metres * Current.ViewDistance / 2500f;
}
