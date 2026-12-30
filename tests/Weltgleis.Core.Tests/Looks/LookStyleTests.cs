using Weltgleis.Core.Looks;
using Weltgleis.Core.Signalling;
using Weltgleis.Core.Terrain;

namespace Weltgleis.Core.Tests.Looks;

public class LookStyleTests
{
    [Fact]
    public void The_styles_in_the_repository_can_be_read()
    {
        var files = Directory.GetFiles(Path.Combine(Repository.Root, "content", "looks"), "*.json");
        Assert.NotEmpty(files);
        foreach (var style in files.Select(f => LookStyle.FromJson(File.ReadAllText(f))))
        {
            Assert.All(style.Platform.Pavings, p => Assert.Contains(p.Pattern, new[] { "asphalt", "bond", "grid" }));
            Assert.All(style.Platform.Pavings, p => Assert.All(p.Colours, c => Assert.Matches("^#[0-9a-f]{6}$", c)));
            Assert.All(style.Masts, m => Assert.Contains(m.Form, new[] { "batten", "lattice", "concrete", "beam" }));
            Assert.All(Enum.GetValues<PlantKind>(), kind => Assert.Contains(style.Trees, t => t.Kind == kind && t.Weight > 0));
            Assert.True(style.Platform.Pavings.Sum(p => p.Weight) > 0 && style.Masts.Sum(m => m.Weight) > 0);
        }
    }

    [Fact]
    public void Every_lamp_of_a_signal_has_its_place_on_the_shield()
    {
        var rules = SignalRules.FromJson(File.ReadAllText(Path.Combine(Repository.Root, "content", "signals", "de-eso.json")));
        var look = LookStyle.FromJson(File.ReadAllText(Path.Combine(Repository.Root, "content", "looks", "de.json"))).Signals;
        foreach (var (type, rule) in rules.Types.Where(t => t.Value.Aspects is not null))
        {
            var shield = look.Shields[type];
            foreach (var lamp in rule.Aspects!.SelectMany(a => a.Lamps))
            {
                var place = Assert.Single(shield.Lamps, l => l.Colour == lamp.Colour && l.X == lamp.X && l.Y == lamp.Y);
                Assert.InRange(Math.Abs(place.At[0]) + place.Radius, 0, shield.Width / 2);
                Assert.InRange(Math.Abs(place.At[1]) + place.Radius, 0, shield.Height / 2);
            }
            // Lamps that are lit together must not be on top of each other.
            foreach (var aspect in rule.Aspects!)
            {
                var places = aspect.Lamps.Select(lamp => shield.Lamps.Single(l => l.Colour == lamp.Colour && l.X == lamp.X && l.Y == lamp.Y)).ToList();
                foreach (var a in places)
                    foreach (var b in places.Where(b => b != a))
                        Assert.True(Math.Sqrt(Math.Pow(a.At[0] - b.At[0], 2) + Math.Pow(a.At[1] - b.At[1], 2)) >= a.Radius + b.Radius);
            }
        }
    }
}
