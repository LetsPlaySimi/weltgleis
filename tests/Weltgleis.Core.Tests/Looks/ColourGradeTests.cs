using Weltgleis.Core.Looks;

namespace Weltgleis.Core.Tests.Looks;

public class ColourGradeTests
{
    private static readonly ColourLook[] Looks = Enum.GetValues<ColourLook>();

    [Fact]
    public void Neutral_changes_nothing()
    {
        var cube = ColourGrade.Cube(ColourLook.Neutral);
        for (var b = 0; b < ColourGrade.Size; b++)
            for (var g = 0; g < ColourGrade.Size; g++)
                for (var r = 0; r < ColourGrade.Size; r++)
                {
                    var at = (g * ColourGrade.Size + r) * 3;
                    byte Expected(int i) => (byte)Math.Round(i * 255.0 / (ColourGrade.Size - 1));
                    Assert.Equal((Expected(r), Expected(g), Expected(b)), (cube[b][at], cube[b][at + 1], cube[b][at + 2]));
                }
    }

    [Fact]
    public void Brighter_stays_brighter_and_nothing_leaves_the_range()
    {
        foreach (var look in Looks)
        {
            var last = -1.0;
            for (var i = 0; i <= 100; i++)
            {
                var (r, g, b) = ColourGrade.Apply(look, i / 100.0, i / 100.0, i / 100.0);
                Assert.All(new[] { r, g, b }, x => Assert.InRange(x, 0, 1));
                Assert.True(r + g + b > last, $"{look} at {i}");
                last = r + g + b;
            }
        }
    }

    [Fact]
    public void Looks_go_where_their_names_say()
    {
        var (r, _, b) = ColourGrade.Apply(ColourLook.Warm, 0.7, 0.7, 0.7);
        Assert.True(r > b);
        (r, _, b) = ColourGrade.Apply(ColourLook.Cold, 0.7, 0.7, 0.7);
        Assert.True(b > r);
        // Faded black is no longer black.
        Assert.True(ColourGrade.Apply(ColourLook.Faded, 0, 0, 0).R > 0.03);
    }
}
