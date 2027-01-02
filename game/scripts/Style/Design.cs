using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Godot;
using Weltgleis.Core.Interface;

namespace Weltgleis.Game.Style;

/// <summary>
/// The look of everything that is not the world: station signs and printed timetables. Square, flat, strong colours. There
/// are two, light and dark, with one layout; over the game both are the same. Lengths are for a screen of 1920 x 1080, and
/// everything grows and shrinks with the window.
/// </summary>
internal static class Design
{
    /// <summary>The colours of one of the two looks.</summary>
    /// <param name="Accent">For the one thing that is done next, and for what is chosen.</param>
    /// <param name="Strong">For what is switched on in a choice.</param>
    public sealed record Palette(Color Paper, Color Ink, Color Accent, Color OnAccent, Color Strong, Color OnStrong, int Border);

    private static readonly Palette Light = new(Colors.White, Colors.Black, new("d60000"), Colors.White, Colors.Black, Colors.White, 3);
    private static readonly Palette Dark = new(Colors.Black, Colors.White, new("ffd100"), Colors.Black, new("ffd100"), Colors.Black, 2);

    public static readonly Color Green = new("007d32"), Amber = new("f07800"), Red = new("d20a0a"), Diesel = new("9a5b20");
    /// <summary>Buttons over the game.</summary>
    public static readonly Color Tool = new(0, 0, 0, 0.5f);

    private static readonly Dictionary<string, FontFile> Fonts = [];
    private static FontVariation? _figures;

    public static FontFile Regular => Load("Barlow-Regular");
    public static FontFile Medium => Load("Barlow-Medium");
    public static FontFile SemiBold => Load("Barlow-SemiBold");
    public static FontFile Bold => Load("Barlow-Bold");
    public static FontFile CondensedSemiBold => Load("BarlowSemiCondensed-SemiBold");
    public static FontFile CondensedBold => Load("BarlowSemiCondensed-Bold");
    /// <summary>The lettering of signs and instruments, for the display over the game.</summary>
    public static FontFile Din => Load("DINishCondensed-Medium", "ttf");
    public static FontFile DinBold => Load("DINishCondensed-Bold", "ttf");
    public static FontFile Icons => Load("FontAwesome7Free-Solid");

    /// <summary>Numbers that change keep their width in it.</summary>
    public static Font Figures => _figures ??= new FontVariation { BaseFont = CondensedBold, OpentypeFeatures = new() { { TextServerManager.GetPrimaryInterface().NameToTag("tnum"), 1 } } };

    private static InterfaceSettings? _settings;

    public static Palette Colour => Settings.Appearance == Appearance.Dark ? Dark : Light;

    public static InterfaceSettings Settings => _settings ??= Read();

    private static string FilePath => ProjectSettings.GlobalizePath("user://interface.json");

    private static FontFile Load(string name, string kind = "otf")
    {
        if (Fonts.TryGetValue(name, out var font)) return font;
        Fonts[name] = font = GD.Load<FontFile>($"res://assets/fonts/{name}.{kind}");
        // They have Latin letters only, and station names come from everywhere.
        font.Fallbacks = [ThemeDB.FallbackFont];
        return font;
    }

    /// <summary>Lets go of the fonts, before the engine goes.</summary>
    public static void Forget()
    {
        _figures?.Dispose();
        _figures = null;
        foreach (var font in Fonts.Values) font.Dispose();
        Fonts.Clear();
    }

    private static InterfaceSettings Read()
    {
        try
        {
            if (File.Exists(FilePath)) return InterfaceSettings.FromJson(File.ReadAllText(FilePath));
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            GD.PushWarning($"Ignoring {FilePath}: {e.Message}");
        }
        return new InterfaceSettings();
    }

    /// <summary>Stores new settings. Another appearance shows on everything that is made afterwards.</summary>
    public static void Change(InterfaceSettings settings)
    {
        if (settings == Settings) return;
        var repaint = settings.Appearance != Settings.Appearance;
        _settings = settings;
        try
        {
            File.WriteAllText(FilePath, settings.ToJson());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            GD.PushWarning($"The settings could not be stored: {e.Message}");
        }
        if (repaint) Apply();
    }

    /// <summary>Gives everything its look. It goes into the theme that everything has that does not say otherwise.</summary>
    public static void Apply() => ThemeDB.GetDefaultTheme().MergeWith(DesignTheme.Make(Colour));
}
