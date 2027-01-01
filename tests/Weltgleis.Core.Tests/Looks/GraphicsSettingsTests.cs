using Weltgleis.Core.Looks;

namespace Weltgleis.Core.Tests.Looks;

public class GraphicsSettingsTests
{
    private static readonly GraphicsPreset[] Presets = Enum.GetValues<GraphicsPreset>();

    [Fact]
    public void Every_level_is_recognised_until_something_is_changed()
    {
        foreach (var preset in Presets)
        {
            var settings = GraphicsSettings.Of(preset);
            Assert.Equal(preset, settings.Preset);
            // Waiting for the screen has nothing to do with the level.
            Assert.Equal(preset, (settings with { VSync = !settings.VSync }).Preset);
            Assert.Null((settings with { Trees = !settings.Trees }).Preset);
            Assert.Null((settings with { TreeDensity = 33 }).Preset);
        }
    }

    [Fact]
    public void The_lowest_level_is_the_plain_look()
    {
        var simple = GraphicsSettings.Of(GraphicsPreset.Simple);
        Assert.False(simple.AnyDetail || simple.Light || simple.Wear);
        Assert.Equal(100, simple.TreeDensity);
        Assert.All(Presets.Skip(1), p => Assert.True(GraphicsSettings.Of(p) is { AnyDetail: true, Light: true, Trees: true }));
    }

    [Fact]
    public void Higher_levels_never_take_anything_away()
    {
        foreach (var (low, high) in Presets.Skip(1).Zip(Presets.Skip(2)).Select(p => (GraphicsSettings.Of(p.First), GraphicsSettings.Of(p.Second))))
        {
            Assert.True(high.ModelDetail >= low.ModelDetail && high.TextureSize >= low.TextureSize && high.Shadows >= low.Shadows);
            Assert.True(high.ViewDistance >= low.ViewDistance && high.TreeDensity >= low.TreeDensity && high.AntiAliasing >= low.AntiAliasing);
        }
    }

    [Fact]
    public void Levels_up_to_ultra_have_none_of_the_newer_effects()
    {
        foreach (var preset in Presets)
            Assert.Equal(preset != GraphicsPreset.Cinematic, GraphicsSettings.Of(preset) == GraphicsSettings.Of(preset).WithoutEffects());
        Assert.Equal(GraphicsPreset.Ultra, GraphicsSettings.Of(GraphicsPreset.Cinematic).WithoutEffects().Preset);
    }

    [Fact]
    public void No_level_has_motion_blur_but_a_chosen_one_is_kept()
    {
        foreach (var preset in Presets) Assert.Equal(0, GraphicsSettings.Of(preset).MotionBlur);
        Assert.Equal(25, GraphicsSettings.FromJson((GraphicsSettings.Of(GraphicsPreset.High) with { MotionBlur = 25 }).ToJson()).MotionBlur);
    }

    // As the version before the newer effects wrote it.
    private const string OldFile = """
        {
          "light": true, "ground": true, "track": true, "catenary": true, "signals": true, "platforms": true, "trees": true, "buildings": true, "wear": true,
          "modelDetail": "MODEL", "textureSize": "TEXTURE", "viewDistance": DISTANCE, "treeDensity": DENSITY, "shadows": "SHADOWS", "ambientOcclusion": SHADE, "antiAliasing": EDGES,
          "vSync": true
        }
        """;

    [Theory]
    [InlineData(GraphicsPreset.Low, "low", "quarter", "1000", "50", "low", "false", "0")]
    [InlineData(GraphicsPreset.Medium, "medium", "half", "1500", "75", "medium", "false", "2")]
    [InlineData(GraphicsPreset.High, "high", "full", "2500", "100", "medium", "true", "4")]
    [InlineData(GraphicsPreset.Ultra, "ultra", "full", "4000", "100", "high", "true", "8")]
    public void A_file_from_before_the_newer_effects_keeps_its_level(GraphicsPreset preset, string model, string texture, string distance, string density, string shadows, string shade, string edges)
    {
        var old = OldFile.Replace("MODEL", model).Replace("TEXTURE", texture).Replace("DISTANCE", distance).Replace("DENSITY", density).Replace("SHADOWS", shadows).Replace("SHADE", shade).Replace("EDGES", edges);
        var read = GraphicsSettings.FromJson(old);
        Assert.Equal(preset, read.Preset);
        Assert.Equal(read, read.WithoutEffects());
    }

    [Fact]
    public void A_file_with_the_old_highest_level_gets_the_new_one_but_a_choice_is_kept()
    {
        var old = (GraphicsSettings.Of(GraphicsPreset.Cinematic) with { AntiAliasing = 8, FineShade = FineShade.Bounce, Realism = Realism.Extreme }).ToJson();
        var read = GraphicsSettings.FromJson(old.Replace("edition", "unknown"));
        Assert.Equal(GraphicsPreset.Cinematic, read.Preset);
        Assert.Equal(Realism.Extreme, read.Realism);
        // Whoever chooses it now means it.
        Assert.Equal(8, GraphicsSettings.FromJson(old).AntiAliasing);
        Assert.Equal(77, GraphicsSettings.FromJson((read with { Resolution = 77 }).ToJson()).Resolution);
        Assert.Equal(GraphicsPreset.Cinematic, (read with { Resolution = 77 }).Preset);
    }

    /// <summary>Whoever does not ask for it keeps the game as it was.</summary>
    [Fact]
    public void Realism_is_off_until_it_is_chosen_and_belongs_to_no_level()
    {
        foreach (var preset in Presets)
        {
            var settings = GraphicsSettings.Of(preset);
            Assert.Equal(Realism.Off, settings.Realism);
            Assert.False(settings.HasStrongLight);
            Assert.Equal(preset, (settings with { Realism = Realism.High }).Preset);
        }
        Assert.Equal(Realism.Off, GraphicsSettings.FromJson("""{ "light": true }""").Realism);
    }

    [Fact]
    public void Realism_is_stored_by_name_and_needs_the_photographed_sky_for_its_light()
    {
        var settings = GraphicsSettings.Of(GraphicsPreset.Low) with { Realism = Realism.Medium };
        Assert.Contains("\"realism\": \"medium\"", settings.ToJson());
        Assert.Equal(settings, GraphicsSettings.FromJson(settings.ToJson()));
        Assert.True(settings.HasStrongLight);
        Assert.False((settings with { Light = false }).HasStrongLight);
    }

    [Fact]
    public void Settings_survive_storage()
    {
        var settings = GraphicsSettings.Of(GraphicsPreset.High) with { Trees = false, TreeDensity = 40, VSync = false, Sky = SkyPicture.Evening, MotionBlur = 30, Colours = ColourLook.Film };
        Assert.Equal(settings, GraphicsSettings.FromJson(settings.ToJson()));
    }

    /// <summary>Numbers would change their meaning as soon as another choice is added in between.</summary>
    [Fact]
    public void Choices_are_stored_by_name()
    {
        var json = GraphicsSettings.Of(GraphicsPreset.Cinematic).ToJson();
        foreach (var expected in new[] { "\"fineShade\": \"fine\"", "\"sky\": \"sharp\"", "\"softShadows\": \"high\"", "\"reflections\": \"everything\"", "\"colours\": \"neutral\"" })
            Assert.Contains(expected, json);
    }

    [Fact]
    public void A_file_from_before_there_was_wear_keeps_its_level()
    {
        foreach (var preset in Presets)
        {
            var old = GraphicsSettings.Of(preset).ToJson().Replace("  \"wear\": true,", "").Replace("  \"wear\": false,", "");
            Assert.DoesNotContain("wear", old);
            Assert.Equal(preset, GraphicsSettings.FromJson(old).Preset);
        }
    }

    [Fact]
    public void A_file_from_another_version_or_with_nonsense_is_corrected()
    {
        var settings = GraphicsSettings.FromJson("""{ "trees": true, "treeDensity": 900, "antiAliasing": 5, "motionBlur": 700, "viewDistance": -1, "rayTracing": "yes" }""");
        Assert.True(settings.Trees);
        Assert.Equal((100, 4, 500), (settings.TreeDensity, settings.AntiAliasing, settings.ViewDistance));
        Assert.Equal(100, settings.MotionBlur);
    }
}
