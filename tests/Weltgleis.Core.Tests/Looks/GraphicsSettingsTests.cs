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
    public void Settings_survive_storage()
    {
        var settings = GraphicsSettings.Of(GraphicsPreset.High) with { Trees = false, TreeDensity = 40, VSync = false };
        Assert.Equal(settings, GraphicsSettings.FromJson(settings.ToJson()));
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
        var settings = GraphicsSettings.FromJson("""{ "trees": true, "treeDensity": 900, "antiAliasing": 5, "viewDistance": -1, "rayTracing": "yes" }""");
        Assert.True(settings.Trees);
        Assert.Equal((100, 4, 500), (settings.TreeDensity, settings.AntiAliasing, settings.ViewDistance));
    }
}
