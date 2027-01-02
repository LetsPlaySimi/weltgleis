using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Weltgleis.Core.Interface;
using Weltgleis.Core.Looks;
using Weltgleis.Core.Protection;
using Weltgleis.Game.Sound;
using Weltgleis.Game.Style;
using Weltgleis.Game.Touch;

namespace Weltgleis.Game;

/// <summary>
/// How the game looks and sounds: light or dark, how loud, and what the player can choose about the graphics — a level for everything, or
/// each thing on its own.
/// </summary>
public partial class SettingsPage(Library library, Action back, Action restyle) : Page(library, "Settings", back, PageLayout.Wide)
{
    // In the order of GraphicsPreset.
    private static readonly string[] Levels = ["Simple", "Low", "Medium", "High", "Ultra", "Cinematic"];

    // Each brings a control up to date after the settings have changed.
    private readonly List<Action<GraphicsSettings>> _update = [];
    private readonly LevelLine _level = new(Levels);
    private Label _effect = null!;

    protected override void Fill()
    {
        Corner.AddChild(new Label { Text = "Appearance", ThemeTypeVariation = DesignTheme.Strong, VerticalAlignment = VerticalAlignment.Center });
        var looks = Enum.GetValues<Appearance>();
        Corner.AddChild(Segments(looks.Select(a => a.ToString()).ToArray(), Array.IndexOf(looks, Design.Settings.Appearance), i =>
        {
            if (looks[i] == Design.Settings.Appearance) return;
            Design.Change(Design.Settings with { Appearance = looks[i] });
            restyle();
        }));

        Column.AddChild(Text("Sound changes at once. A change of the graphics shows with the next route that you open; the game does not have to be started again."));
        var list = AddList();
        var all = new VBoxContainer();
        all.AddThemeConstantOverride("separation", 28);
        var room = new MarginContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        room.AddThemeConstantOverride("margin_right", 16);
        room.AddChild(all);
        list.AddChild(room);

        AddDriving(all);
        AddSound(all);
        all.AddChild(new Label { Text = "Graphics", ThemeTypeVariation = DesignTheme.Heading });
        _level.Chosen += i => Change(_ => GraphicsSettings.Of((GraphicsPreset)i) with { VSync = Graphics.Current.VSync, Realism = Graphics.Current.Realism });
        _update.Add(s => _level.Level = s.Preset is { } preset ? (int)preset : -1);
        all.AddChild(_level);
        all.AddChild(_effect = new Label { ThemeTypeVariation = DesignTheme.Note, HorizontalAlignment = HorizontalAlignment.Center });

        all.AddChild(new Label { Text = "Realism", ThemeTypeVariation = DesignTheme.Heading });
        var realism = new LevelLine(Enum.GetValues<Realism>().Select(r => r.ToString()).ToArray());
        realism.Chosen += i => Change(s => s with { Realism = (Realism)i });
        _update.Add(s => realism.Level = (int)s.Realism);
        all.AddChild(realism);
        var about = new Label { ThemeTypeVariation = DesignTheme.Note, HorizontalAlignment = HorizontalAlignment.Center };
        _update.Add(s => about.Text = Describe(s));
        all.AddChild(about);

        var two = Side(all);
        var real = Group(two, "What looks real", 700);
        Switch(real, "Sky and light", s => s.Light, (s, on) => s with { Light = on });
        Switch(real, "Ground: grass and earth", s => s.Ground, (s, on) => s with { Ground = on });
        Switch(real, "Trees and bushes", s => s.Trees, (s, on) => s with { Trees = on });
        Switch(real, "Track: rails, sleepers and ballast", s => s.Track, (s, on) => s with { Track = on });
        Switch(real, "Overhead line", s => s.Catenary, (s, on) => s with { Catenary = on });
        Switch(real, "Signals", s => s.Signals, (s, on) => s with { Signals = on });
        Switch(real, "Platforms, roofs and shelters", s => s.Platforms, (s, on) => s with { Platforms = on });
        Switch(real, "Houses, roads, walls and bridges", s => s.Buildings, (s, on) => s with { Buildings = on });
        Switch(real, "Dirt and wear on trains", s => s.Wear, (s, on) => s with { Wear = on });

        var effort = Group(two, "How much effort");
        Choice(effort, "Models", [ModelDetail.Low, ModelDetail.Medium, ModelDetail.High, ModelDetail.Ultra], d => d.ToString(), s => s.ModelDetail, (s, v) => s with { ModelDetail = v });
        Choice(effort, "Textures", [TextureSize.Quarter, TextureSize.Half, TextureSize.Full],
            t => t switch { TextureSize.Quarter => "Low", TextureSize.Half => "Medium", _ => "High" }, s => s.TextureSize, (s, v) => s with { TextureSize = v });
        Choice(effort, "View distance", [500, 1000, 1500, 2500, 4000, 6000], m => m < 1000 ? $"{m} m" : FormattableString.Invariant($"{m / 1000.0:0.#} km"), s => s.ViewDistance, (s, v) => s with { ViewDistance = v });
        Choice(effort, "Number of trees and bushes", [0, 25, 50, 75, 100], p => p == 0 ? "None" : $"{p} %", s => s.TreeDensity, (s, v) => s with { TreeDensity = v });
        Choice(effort, "Shadows", Enum.GetValues<ShadowQuality>(), q => q.ToString(), s => s.Shadows, (s, v) => s with { Shadows = v });
        Switch(effort, "Soft shade in corners", s => s.AmbientOcclusion, (s, on) => s with { AmbientOcclusion = on });
        Choice(effort, "Smooth edges", [0, 2, 4, 8], n => n == 0 ? "Off" : $"{n}x", s => s.AntiAliasing, (s, v) => s with { AntiAliasing = v });
        Choice(effort, "Resolution of the world", [0, 50, 67, 77, 100], p => p == 0 ? "Automatic" : $"{p} %", s => s.Resolution, (s, v) => s with { Resolution = v });
        Switch(effort, "Wait for the screen (VSync)", s => s.VSync, (s, on) => s with { VSync = on });

        var head = new VBoxContainer();
        head.AddThemeConstantOverride("separation", 4);
        all.AddChild(head);
        head.AddChild(new Label { Text = "Newer effects", ThemeTypeVariation = DesignTheme.Heading });
        head.AddChild(Note("They come on top of everything above and are off in the levels up to Ultra. The costs are ms for each picture on an RTX 2060 at 1920 x 1080. For 60 pictures per second there are 16.7 ms, and High needs 7 to 14 of them."));
        if (!Graphics.HasForwardPlus) head.AddChild(Note("This device cannot show reflections, rays of light, motion blur and reflected light. The game leaves them out."));

        var columns = Side(all);
        var (first, second) = (Group(columns, "", 0), Group(columns, ""));
        Switch(first, "Relief (normal maps)", s => s.Relief, (s, on) => s with { Relief = on },
            "Joints of bricks, tiles, stones and grass stand out, also further away. Costs next to nothing.");
        Switch(first, "Gloss (roughness maps)", s => s.Gloss, (s, on) => s with { Gloss = on },
            "Clean and polished places shine, dusty ones do not. Costs next to nothing.");
        Choice(first, "Fine shade in corners", Enum.GetValues<FineShade>(), v => v switch { FineShade.Fine => "Fine", FineShade.Bounce => "Reflected light", _ => "Off" }, s => s.FineShade, (s, v) => s with { FineShade = v },
            "Ambient occlusion: darker below platforms, trains and trees. With reflected light, bright surfaces also light up what is beside them. Fine 0.7 ms, with reflected light 1 to 3 ms.");
        Choice(first, "Sky", Enum.GetValues<SkyPicture>(), v => v switch { SkyPicture.Sharp => "The same, sharper", SkyPicture.Clear => "Clear", SkyPicture.Evening => "Evening", SkyPicture.Overcast => "Overcast", _ => "Fair weather" }, s => s.Sky, (s, v) => s with { Sky = v },
            "Photographed skies with a sun to match. Needs \"Sky and light\". Costs next to nothing.");
        Choice(first, "Soft shadows", Enum.GetValues<EffectQuality>(), v => v.ToString(), s => s.SoftShadows, (s, v) => s with { SoftShadows = v },
            "Sharp at the foot of a mast, softer the further the shadow falls. Needs \"Shadows\". Low 1 to 2 ms, high 2 to 6 ms.");
        Choice(first, "Reflections", Enum.GetValues<Reflections>(), v => v switch { Reflections.Water => "Water", Reflections.Everything => "All smooth", _ => "Sky only" }, s => s.Reflections, (s, v) => s with { Reflections = v },
            "Rivers and lakes mirror what stands around them: 5 ms near water, otherwise 0.5 ms. On everything smooth 1 ms more.");
        Switch(second, "Light through leaves and grass", s => s.Translucency, (s, on) => s with { Translucency = on },
            "Trees and meadows glow when the sun is behind them. Up to 1 ms.");
        Choice(second, "Smoke, dust and sparks", Enum.GetValues<EffectQuality>(), v => v switch { EffectQuality.Low => "Few", EffectQuality.High => "Many", _ => "Off" }, s => s.Particles, (s, v) => s with { Particles = v },
            "Exhaust of diesel engines, brake dust, sparks at wheels and wire, leaves in the wake of the train. Less than 0.5 ms.");
        Choice(second, "Rays of light and haze", Enum.GetValues<EffectQuality>(), v => v.ToString(), s => s.VolumetricLight, (s, v) => s with { VolumetricLight = v },
            "The sun draws rays between trees and under roofs. Low 0.5 ms, high 1 to 1.5 ms.");
        Choice(second, "Motion blur", [0, 25, 50, 75, 100], p => p == 0 ? "Off" : $"{p} %", s => s.MotionBlur, (s, v) => s with { MotionBlur = v },
            "Above 120 km/h the landscape is blurred a little. The train and the cab stay sharp. Up to 2 ms.");
        Choice(second, "Colours", Enum.GetValues<ColourLook>(), v => v.ToString(), s => s.Colours, (s, v) => s with { Colours = v },
            "Neutral leaves the picture as it is. Costs nothing that can be measured.");
    }

    private void AddDriving(VBoxContainer all)
    {
        all.AddChild(new Label { Text = "Driving", ThemeTypeVariation = DesignTheme.Heading });
        var rows = Group(Side(all), "");
        var about = Note("");
        void Show() => about.Text = Describe(Design.Settings.Protection);
        var levels = Enum.GetValues<ProtectionLevel>();
        Row(rows, LineOf("Train protection", levels, l => l switch { ProtectionLevel.Off => "Off", ProtectionLevel.Vigilance => "Sifa", _ => "Sifa and PZB" }, i =>
        {
            Design.Change(Design.Settings with { Protection = levels[i] });
            Show();
        }, select => select(Array.IndexOf(levels, Design.Settings.Protection))), "");
        Show();
        rows.AddChild(about);
        rows.AddChild(new Control { CustomMinimumSize = new Vector2(0, 12) });
    }

    // A tablet has buttons with names instead.
    private static string WithKey(int number) => TouchMode.IsOn ? "" : $" (key {number})";

    private static string Describe(ProtectionLevel level) => level switch
    {
        ProtectionLevel.Off => "Nobody watches you, and a signal at stop does not stop the train. With the Sifa you show that you are awake, with the PZB also that you obey the signals, as in Germany. Holds from the next drive on.",
        ProtectionLevel.Vigilance => $"Every 30 seconds a lamp asks whether you are awake, then a buzzer, and 5 seconds after the lamp the train brakes. Press the pedal{WithKey(1)}. Holds from the next drive on.",
        _ => $"Every 30 seconds a lamp asks whether you are awake: Sifa{WithKey(1)}. A signal that announces a stop or a low speed wants to be acknowledged within 4 seconds: Wachsam{WithKey(2)}. Then the train has to slow down. "
            + $"Frei{WithKey(3)} releases you, if the next signal is clear, and after a forced braking. Befehl{WithKey(4)} is held to pass a signal at stop. Lamps and words in the game say what is going on. Holds from the next drive on.",
    };

    private readonly List<Action<SoundSettings>> _updateSound = [];

    private void AddSound(VBoxContainer all)
    {
        all.AddChild(new Label { Text = "Sound", ThemeTypeVariation = DesignTheme.Heading });
        var columns = Side(all);
        var (first, second) = (Group(columns, "", 0), Group(columns, ""));
        var mute = SwitchOf("No sound at all");
        mute.Toggled += on => ChangeSound(s => s with { Muted = on });
        _updateSound.Add(s => mute.SetPressedNoSignal(s.Muted));
        Row(first, mute, "");
        Volume(first, "Everything", s => s.All, (s, v) => s with { All = v });
        Volume(second, "Train", s => s.Train, (s, v) => s with { Train = v });
        Volume(second, "Surroundings", s => s.Surroundings, (s, v) => s with { Surroundings = v }, "Birds by day, while the train is slow.");
        Volume(first, "Messages", s => s.Interface, (s, v) => s with { Interface = v }, "Warnings of the train protection.");
    }

    private void Volume(VBoxContainer rows, string text, Func<SoundSettings, int> get, Func<SoundSettings, int, SoundSettings> set, string about = "")
    {
        int[] values = [0, 20, 40, 60, 80, 100];
        Row(rows, LineOf(text, values, v => v == 0 ? "Off" : $"{v} %", i => ChangeSound(s => set(s, values[i])), select => _updateSound.Add(s => select(Array.IndexOf(values, get(s))))), about);
    }

    private void ChangeSound(Func<SoundSettings, SoundSettings> change)
    {
        Volumes.Change(change(Volumes.Current));
        Update();
    }

    private static string Describe(GraphicsSettings settings) => settings.Realism switch
    {
        _ when !settings.Light => "Needs \"Sky and light\".",
        Realism.Off => "Comes on top of every level. Off is the game as it was before.",
        Realism.Light => "A strong sun, dark shade and full colours. Costs nothing.",
        Realism.Medium => "Light, and shiny paint, fine shade, and shadows of sleepers and stones. About 3 ms.",
        Realism.High => "Medium, and deep ballast, blades of grass, humps in the ground, houses with rooms and chimneys, and dents in old trains. About 5 ms.",
        _ => "High, and twice as much grass, reflections, soft shadows and rays of light. About 11 ms: only for fast graphics cards.",
    };

    public override void Open() => Update();

    private void Change(Func<GraphicsSettings, GraphicsSettings> change)
    {
        Graphics.Change(change(Graphics.Current), GetViewport());
        Update();
    }

    private void Update()
    {
        var settings = Graphics.Current;
        foreach (var update in _update) update(settings);
        foreach (var update in _updateSound) update(Volumes.Current);
        _effect.Text = !settings.AnyDetail && !settings.Light ? "Everything has its plain look. Models and textures then make no difference."
            : settings.Preset switch
            {
                null => "Own choice: not one of the levels.",
                GraphicsPreset.Simple => "Plain colours, no textures.",
                GraphicsPreset.Low => "For computers without a graphics card of their own.",
                GraphicsPreset.Medium => "For older graphics cards.",
                GraphicsPreset.High => "For graphics cards of the middle class.",
                GraphicsPreset.Ultra => "For fast graphics cards.",
                _ => "Ultra with all newer effects, for the fastest graphics cards and for pictures.",
            };
    }

    // ---- Controls

    private static HBoxContainer Side(Container into)
    {
        var two = new HBoxContainer();
        two.AddThemeConstantOverride("separation", (int)Gap);
        into.AddChild(two);
        return two;
    }

    /// <summary>A framed box with rows, with what they have in common above it.</summary>
    /// <param name="width">Or 0 for as much as there is, shared with the others.</param>
    private static VBoxContainer Group(HBoxContainer into, string title, float width = 0)
    {
        var column = new VBoxContainer { CustomMinimumSize = new Vector2(width, 0) };
        if (width == 0) column.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        into.AddChild(column);
        if (title.Length > 0) column.AddChild(new Label { Text = title, ThemeTypeVariation = DesignTheme.Heading });
        var box = new PanelContainer { ThemeTypeVariation = DesignTheme.Framed };
        column.AddChild(box);
        var margin = new MarginContainer();
        foreach (var (side, air) in new[] { ("left", 26), ("right", 26), ("top", 6), ("bottom", 6) }) margin.AddThemeConstantOverride($"margin_{side}", air);
        box.AddChild(margin);
        var rows = new VBoxContainer();
        rows.AddThemeConstantOverride("separation", 0);
        margin.AddChild(rows);
        return rows;
    }

    private static void Row(VBoxContainer rows, Control control, string about)
    {
        if (rows.GetChildCount() > 0)
        {
            var rule = new HSeparator();
            rule.AddThemeConstantOverride("separation", 2);
            rows.AddChild(rule);
        }
        var row = new VBoxContainer();
        row.AddThemeConstantOverride("separation", 0);
        control.CustomMinimumSize = new Vector2(0, 68);
        row.AddChild(control);
        if (about.Length > 0)
        {
            row.AddChild(Note(about));
            row.AddChild(new Control { CustomMinimumSize = new Vector2(0, 12) });
        }
        rows.AddChild(row);
    }

    private static CheckButton SwitchOf(string text)
    {
        var box = new CheckButton { Text = text, FocusMode = FocusModeEnum.None };
        box.AddThemeFontOverride("font", Design.Medium);
        return box;
    }

    private void Switch(VBoxContainer rows, string text, Func<GraphicsSettings, bool> get, Func<GraphicsSettings, bool, GraphicsSettings> set, string about = "")
    {
        var box = SwitchOf(text);
        box.Toggled += on =>
        {
            if (on != get(Graphics.Current)) Change(s => set(s, on));
        };
        _update.Add(s => box.SetPressedNoSignal(get(s)));
        Row(rows, box, about);
    }

    private void Choice<T>(VBoxContainer rows, string text, T[] values, Func<T, string> name, Func<GraphicsSettings, T> get, Func<GraphicsSettings, T, GraphicsSettings> set, string about = "") =>
        Row(rows, LineOf(text, values, name, i => Change(s => set(s, values[i])), select => _update.Add(s => select(Array.IndexOf(values, get(s))))), about);

    /// <param name="choose">Is told the number of the value that the player has chosen.</param>
    /// <param name="bind">Is given what marks the value with a number, or none of them for -1.</param>
    private static HBoxContainer LineOf<T>(string text, T[] values, Func<T, string> name, Action<int> choose, Action<Action<int>> bind)
    {
        var line = new HBoxContainer();
        line.AddChild(new Label { Text = text, SizeFlagsHorizontal = SizeFlags.ExpandFill, VerticalAlignment = VerticalAlignment.Center });
        // Many or long names would not fit side by side.
        if (values.Sum(v => name(v).Length + 3) > 48)
        {
            var options = new OptionButton { FocusMode = FocusModeEnum.None, ThemeTypeVariation = DesignTheme.Small, SizeFlagsVertical = SizeFlags.ShrinkCenter };
            foreach (var value in values) options.AddItem(name(value));
            options.ItemSelected += i => choose((int)i);
            bind(at => options.Selected = at);
            line.AddChild(options);
        }
        else
        {
            var blocks = Segments(values.Select(name).ToArray(), -1, choose);
            // A number from a changed file that is not in the list leaves all of them unmarked.
            bind(at =>
            {
                for (var i = 0; i < values.Length; i++) blocks.GetChild<Button>(i).SetPressedNoSignal(i == at);
            });
            line.AddChild(blocks);
        }
        return line;
    }

    /// <summary>What an effect does and costs, below its control.</summary>
    private static Label Note(string text) => new()
    {
        Text = text,
        ThemeTypeVariation = DesignTheme.Note,
        AutowrapMode = TextServer.AutowrapMode.WordSmart,
        CustomMinimumSize = new Vector2(100, 0),
    };
}
