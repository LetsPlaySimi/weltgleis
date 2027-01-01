namespace Weltgleis.Core.Tests.Looks;

/// <summary>The game puts the textures of all materials into two stacks, see Materials.cs.</summary>
public class MaterialStackTests
{
    /// <summary>
    /// A stack needs one format. With "Automatic" (0), Godot gives a gray texture ASTC blocks of 8 x 8 and a texture with colors
    /// blocks of 4 x 4. Then the stack fails on an iPad, and the world is magenta. A computer uses BC7 for all, and shows no error.
    /// </summary>
    [Theory]
    [InlineData("color")]
    [InlineData("surface")]
    public void All_textures_of_a_stack_get_the_same_format_on_a_tablet(string kind)
    {
        var files = Directory.GetFiles(Path.Combine(Repository.Root, "game", "assets", "materials"), $"*_{kind}.jpg.import");
        Assert.NotEmpty(files);
        Assert.All(files, file =>
        {
            var lines = File.ReadAllLines(file);
            Assert.Contains("compress/mode=2", lines);
            Assert.Contains("compress/high_quality=true", lines);
            Assert.Contains("compress/high_quality_mode=1", lines);
        });
    }
}
