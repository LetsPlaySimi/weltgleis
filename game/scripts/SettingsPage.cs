using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Weltgleis.Core.Interface;
using Weltgleis.Core.Looks;
using Weltgleis.Game.Style;

namespace Weltgleis.Game;

/// <summary>What the player can choose about the graphics: a level for everything, or each thing on its own.</summary>
public partial class SettingsPage(Library library, Action back, Action restyle) : Page(library, "Settings")
{
    private static readonly string[] Levels = ["Simple: plain colours, no textures", "Low", "Medium", "High", "Ultra", "Cinematic: Ultra with all newer effects"];
    private const string Own = "Own choice";

    // Each brings a control up to date after the settings have changed.
    private readonly List<Action<GraphicsSettings>> _update = [];
    private Label _effect = null!;

    protected override void Fill()
    {
        var looks = new HBoxContainer();
        looks.AddThemeConstantOverride("separation", 0);
        looks.AddChild(new Label { Text = "Appearance", ThemeTypeVariation = DesignTheme.Strong, SizeFlagsHorizontal = SizeFlags.ExpandFill });
        var group = new ButtonGroup();
        foreach (var appearance in Enum.GetValues<Appearance>())
        {
            var choice = new Button { Text = appearance.ToString(), ToggleMode = true, ButtonGroup = group, FocusMode = FocusModeEnum.None, ThemeTypeVariation = DesignTheme.Small };
            choice.SetPressedNoSignal(appearance == Design.Settings.Appearance);
            choice.Pressed += () =>
            {
                if (appearance == Design.Settings.Appearance) return;
                Design.Change(Design.Settings with { Appearance = appearance });
                restyle();
            };
            looks.AddChild(choice);
        }
        Column.AddChild(looks);
        Column.AddChild(Text("Graphics. A change shows with the next route that you open; the game does not have to be started again."));
        var list = AddList();

        var level = new OptionButton { FocusMode = FocusModeEnum.None };
        foreach (var name in Levels) level.AddItem(name);
        level.AddItem(Own);
        level.SetItemDisabled(Levels.Length, true);
        level.ItemSelected += i => Change(_ => GraphicsSettings.Of((GraphicsPreset)i) with { VSync = Graphics.Current.VSync });
        _update.Add(s => level.Selected = s.Preset is { } preset ? (int)preset : Levels.Length);
        list.AddChild(Line("Level", level));

        list.AddChild(new HSeparator());
        list.AddChild(new Label { Text = "What looks real" });
        Switch(list, "Sky and light", s => s.Light, (s, on) => s with { Light = on });
        Switch(list, "Ground: grass and earth", s => s.Ground, (s, on) => s with { Ground = on });
        Switch(list, "Trees and bushes", s => s.Trees, (s, on) => s with { Trees = on });
        Switch(list, "Track: rails, sleepers and ballast", s => s.Track, (s, on) => s with { Track = on });
        Switch(list, "Overhead line", s => s.Catenary, (s, on) => s with { Catenary = on });
        Switch(list, "Signals", s => s.Signals, (s, on) => s with { Signals = on });
        Switch(list, "Platforms, roofs and shelters", s => s.Platforms, (s, on) => s with { Platforms = on });
        Switch(list, "Houses, roads, walls and bridges", s => s.Buildings, (s, on) => s with { Buildings = on });
        Switch(list, "Dirt and wear on trains", s => s.Wear, (s, on) => s with { Wear = on });

        list.AddChild(new HSeparator());
        list.AddChild(new Label { Text = "How much effort" });
        Choice(list, "Models", [ModelDetail.Low, ModelDetail.Medium, ModelDetail.High, ModelDetail.Ultra], d => d.ToString(), s => s.ModelDetail, (s, v) => s with { ModelDetail = v });
        Choice(list, "Textures", [TextureSize.Quarter, TextureSize.Half, TextureSize.Full],
            t => t switch { TextureSize.Quarter => "Low", TextureSize.Half => "Medium", _ => "High" }, s => s.TextureSize, (s, v) => s with { TextureSize = v });
        Choice(list, "View distance", [500, 1000, 1500, 2500, 4000, 6000], m => m < 1000 ? $"{m} m" : FormattableString.Invariant($"{m / 1000.0:0.#} km"), s => s.ViewDistance, (s, v) => s with { ViewDistance = v });
        Choice(list, "Number of trees and bushes", [0, 25, 50, 75, 100], p => p == 0 ? "None" : $"{p} %", s => s.TreeDensity, (s, v) => s with { TreeDensity = v });
        Choice(list, "Shadows", Enum.GetValues<ShadowQuality>(), q => q.ToString(), s => s.Shadows, (s, v) => s with { Shadows = v });
        Switch(list, "Soft shade in corners", s => s.AmbientOcclusion, (s, on) => s with { AmbientOcclusion = on });
        Choice(list, "Smooth edges", [0, 2, 4, 8], n => n == 0 ? "Off" : $"{n}x", s => s.AntiAliasing, (s, v) => s with { AntiAliasing = v });
        Switch(list, "Wait for the screen (VSync)", s => s.VSync, (s, on) => s with { VSync = on });

        list.AddChild(new HSeparator());
        list.AddChild(new Label { Text = "Newer effects" });
        list.AddChild(Small("They come on top of everything above and are off in the levels up to Ultra. The costs are ms for each picture on an RTX 2060 at 1920 x 1080. For 60 pictures per second there are 16.7 ms, and High needs 7 to 14 of them."));
        Switch(list, "Relief (normal maps)", s => s.Relief, (s, on) => s with { Relief = on });
        list.AddChild(Small("Joints of bricks, tiles, stones and grass stand out, also further away. Costs next to nothing."));
        Switch(list, "Gloss (roughness maps)", s => s.Gloss, (s, on) => s with { Gloss = on });
        list.AddChild(Small("Clean and polished places shine, dusty ones do not. Costs next to nothing."));
        Choice(list, "Fine shade in corners (ambient occlusion)", Enum.GetValues<FineShade>(), v => v switch { FineShade.Fine => "Fine", FineShade.Bounce => "With reflected light", _ => "Off" }, s => s.FineShade, (s, v) => s with { FineShade = v });
        list.AddChild(Small("Darker below platforms, trains and trees. With reflected light, bright surfaces also light up what is beside them. Fine 0.7 ms, with reflected light 1 to 3 ms."));
        Choice(list, "Sky", Enum.GetValues<SkyPicture>(), v => v switch { SkyPicture.Sharp => "The same, sharper", SkyPicture.Clear => "Clear", SkyPicture.Evening => "Evening", SkyPicture.Overcast => "Overcast", _ => "Fair weather" }, s => s.Sky, (s, v) => s with { Sky = v });
        list.AddChild(Small("Photographed skies with a sun to match. Needs \"Sky and light\". Costs next to nothing."));
        Choice(list, "Soft shadows", Enum.GetValues<EffectQuality>(), v => v.ToString(), s => s.SoftShadows, (s, v) => s with { SoftShadows = v });
        list.AddChild(Small("Sharp at the foot of a mast, softer the further the shadow falls. Needs \"Shadows\". Low 1 to 2 ms, high 2 to 6 ms."));
        Choice(list, "Reflections", Enum.GetValues<Reflections>(), v => v switch { Reflections.Water => "On water", Reflections.Everything => "On everything smooth", _ => "Sky only" }, s => s.Reflections, (s, v) => s with { Reflections = v });
        list.AddChild(Small("Rivers and lakes mirror what stands around them: 5 ms near water, otherwise 0.5 ms. On everything smooth 1 ms more."));
        Switch(list, "Light through leaves and grass", s => s.Translucency, (s, on) => s with { Translucency = on });
        list.AddChild(Small("Trees and meadows glow when the sun is behind them. Up to 1 ms."));
        Choice(list, "Smoke, dust and sparks", Enum.GetValues<EffectQuality>(), v => v switch { EffectQuality.Low => "Few", EffectQuality.High => "Many", _ => "Off" }, s => s.Particles, (s, v) => s with { Particles = v });
        list.AddChild(Small("Exhaust of diesel engines, brake dust, sparks at wheels and wire, leaves in the wake of the train. Less than 0.5 ms."));
        Choice(list, "Rays of light and haze", Enum.GetValues<EffectQuality>(), v => v.ToString(), s => s.VolumetricLight, (s, v) => s with { VolumetricLight = v });
        list.AddChild(Small("The sun draws rays between trees and under roofs. Low 0.5 ms, high 1 to 1.5 ms."));
        Choice(list, "Motion blur", [0, 25, 50, 75, 100], p => p == 0 ? "Off" : $"{p} %", s => s.MotionBlur, (s, v) => s with { MotionBlur = v });
        list.AddChild(Small("What passes by quickly is blurred. The cab and the displays stay sharp. 2 ms."));
        Choice(list, "Colours", Enum.GetValues<ColourLook>(), v => v.ToString(), s => s.Colours, (s, v) => s with { Colours = v });
        list.AddChild(Small("Neutral is the picture as it always was. Costs nothing that can be measured."));
        if (!Graphics.HasForwardPlus) list.AddChild(Small("This device cannot show reflections, rays of light, motion blur and reflected light. The game leaves them out."));

        Column.AddChild(_effect = Text());
        Column.AddChild(Button("Back", back));
    }

    public override void Open()
    {
        Update();
        var network = Library.Sections.Network();
        Map.Show(network);
        Map.LookAt(network.Sections.SelectMany(s => s.Points));
    }

    private void Change(Func<GraphicsSettings, GraphicsSettings> change)
    {
        Graphics.Change(change(Graphics.Current), GetViewport());
        Update();
    }

    private void Update()
    {
        var settings = Graphics.Current;
        foreach (var update in _update) update(settings);
        _effect.Text = !settings.AnyDetail && !settings.Light ? "Everything has its plain look. Models and textures then make no difference."
            : settings.Preset is { } preset and not GraphicsPreset.Simple ? preset switch
            {
                GraphicsPreset.Low => "For computers without a graphics card of their own.",
                GraphicsPreset.Medium => "For older graphics cards.",
                GraphicsPreset.High => "For graphics cards of the middle class.",
                GraphicsPreset.Ultra => "For fast graphics cards.",
                _ => "For the fastest graphics cards, and for pictures.",
            } : "";
    }

    // ---- Controls

    private void Switch(VBoxContainer list, string text, Func<GraphicsSettings, bool> get, Func<GraphicsSettings, bool, GraphicsSettings> set)
    {
        var box = new CheckBox { Text = text, FocusMode = FocusModeEnum.None };
        box.Toggled += on =>
        {
            if (on != get(Graphics.Current)) Change(s => set(s, on));
        };
        _update.Add(s => box.SetPressedNoSignal(get(s)));
        list.AddChild(box);
    }

    private void Choice<T>(VBoxContainer list, string text, T[] values, Func<T, string> name, Func<GraphicsSettings, T> get, Func<GraphicsSettings, T, GraphicsSettings> set)
    {
        var options = new OptionButton { FocusMode = FocusModeEnum.None };
        foreach (var value in values) options.AddItem(name(value));
        options.ItemSelected += i => Change(s => set(s, values[i]));
        // A number from a changed file that is not in the list is shown as nothing.
        _update.Add(s => options.Selected = Array.IndexOf(values, get(s)));
        list.AddChild(Line(text, options));
    }

    /// <summary>What an effect does and costs, below its control.</summary>
    private static Label Small(string text)
    {
        var label = new Label { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart, Modulate = new Color(1, 1, 1, 0.6f) };
        label.AddThemeFontSizeOverride("font_size", 12);
        return label;
    }

    private static HBoxContainer Line(string text, OptionButton options)
    {
        var line = new HBoxContainer();
        line.AddChild(new Label { Text = text, SizeFlagsHorizontal = SizeFlags.ExpandFill });
        options.CustomMinimumSize = new Vector2(120, 0);
        line.AddChild(options);
        return line;
    }
}
