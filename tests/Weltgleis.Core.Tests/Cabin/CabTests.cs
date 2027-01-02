using System.Text.Json;
using Weltgleis.Core.Braking;
using Weltgleis.Core.Cabin;
using Weltgleis.Core.Simulation;
using Weltgleis.Core.Variables;

namespace Weltgleis.Core.Tests.Cabin;

public class CabTests
{
    private static VariableRegistry Registry(double speed = 80)
    {
        var registry = new VariableRegistry();
        registry.Add(new Variable("loco.speed_kmh", VariableKind.Number, "km/h", () => speed));
        registry.Add(new Variable("track.stop.name", () => "Rheydt Hbf"));
        return registry;
    }

    [Theory]
    [InlineData("1 + 2 * 3", 7.0)]
    [InlineData("(1 + 2) * 3 - -4", 13.0)]
    [InlineData("10 / 4 % 2", 0.5)]
    [InlineData("1 / 0", 0.0)]
    [InlineData("loco.speed_kmh / 2", 40.0)]
    [InlineData("loco.speed_kmh > 50 and not (loco.speed_kmh >= 100)", 1.0)]
    [InlineData("loco.speed_kmh == 80 ? 5 : 6", 5.0)]
    [InlineData("0 or 0 ? 1 : 0 ? 2 : 3", 3.0)]
    [InlineData("max(min(loco.speed_kmh, 30), abs(-7)) + round(2.5) + floor(1.9)", 34.0)]
    [InlineData("1 < 2 == 1", null)]
    [InlineData("1 +", null)]
    [InlineData("loco.speed_kmh loco.speed_kmh", null)]
    [InlineData("system(1)", null)]
    [InlineData("no.such.value", null)]
    [InlineData("track.stop.name", null)]
    [InlineData("", null)]
    public void FormulasCalculate(string text, double? expected)
    {
        if (expected is null) Assert.Throws<CabException>(() => Expression.Parse(text).Bind(Registry()));
        else Assert.Equal(expected.Value, Expression.Parse(text).Bind(Registry())(), 9);
    }

    [Fact]
    public void DeeplyNestedFormulasAreRefused()
    {
        Assert.Throws<CabException>(() => Expression.Parse(new string('(', 200) + "1" + new string(')', 200)));
        Assert.Throws<CabException>(() => Expression.Parse(string.Concat(Enumerable.Repeat("not ", 100)) + "1"));
        Assert.Throws<CabException>(() => Expression.Parse(new string('1', 1000)));
    }

    [Theory]
    [InlineData("{loco.speed_kmh:0} km/h", "80 km/h")]
    [InlineData("{loco.speed_kmh / 3.6:0.0}", "22.2")]
    [InlineData("{loco.speed_kmh}", "80")]
    [InlineData("{loco.speed_kmh:+0} {-1:+0} {0 - 0.1:+0}", "+80 -1 0")]
    [InlineData("Next: {track.stop.name}", "Next: Rheydt Hbf")]
    [InlineData("{45296:time} {45296:clock}", "12:34:56 12:34")]
    [InlineData("{loco.speed_kmh > 50 ? 1 : 2}", "1")]
    [InlineData("plain", "plain")]
    public void TextsHaveValuesInThem(string text, string expected) => Assert.Equal(expected, TextTemplate.Parse(text).Bind(Registry())());

    private static Cab Make(string json, out VariableRegistry registry, out TrainSimulation train)
    {
        var definition = CabDefinition.FromJson(json, strict: true);
        Assert.Empty(definition.Problems());
        train = TestTrains.Train();
        TrainVariables.Register(registry = new VariableRegistry(), train);
        return new Cab(definition, registry);
    }

    [Fact]
    public void LeversMoveTheirVariablesAndClickIntoPlace()
    {
        var cab = Make("""
            {"format":1,"controls":[
              {"part":"power","kind":"lever","variable":"cab.combined_lever","positions":[0],"turn":{"axis":"x","points":[[-1,-40],[0,0],[1,20]]}},
              {"part":"brake","kind":"lever","variable":"cab.brake_lever","positions":[0],"springs":true,"slide":{"axis":"y","points":[[-1,-0.1],[1,0.1]]}},
              {"part":"parking","kind":"switch","variable":"cab.parking_brake"},
              {"part":"direction","kind":"switch","variable":"cab.reverser","positions":[-1,0,1]},
              {"part":"sand","kind":"button","press":[{"set":"cab.sander"}],"release":[{"set":"cab.sander","to":"0"}]}]}
            """, out var registry, out var train);
        Assert.Empty(cab.Problems);
        Cab.Control Find(string part) => cab.Controls.Single(c => c.Definition.Part == part);

        var power = Find("power");
        power.Press();
        power.MoveTo(5);
        Assert.Equal(1, train.Controls.CombinedLever);
        Assert.Equal(20, power.Definition.Turn!.At(power.Value));
        power.MoveTo(0.03);
        power.Release();
        Assert.Equal(0, train.Controls.CombinedLever);
        // The picture follows whoever moves the lever.
        registry["cab.combined_lever"].TryWrite(-0.5);
        Assert.Equal(-20, power.Definition.Turn.At(power.Value));

        var brake = Find("brake");
        brake.Press();
        brake.MoveTo(2);
        Assert.Equal((BrakeValvePosition.Service, 1), (train.Controls.BrakeValve, train.Controls.ServiceBrake));
        brake.Release();
        Assert.Equal(BrakeValvePosition.Running, train.Controls.BrakeValve);

        void Click(string part) { Find(part).Press(); Find(part).Release(); }
        Click("parking");
        Assert.True(train.Controls.ParkingBrake);
        Click("parking");
        Assert.False(train.Controls.ParkingBrake);
        Click("direction");
        Assert.Equal(1, train.Controls.Reverser);
        Click("direction");
        Assert.Equal(-1, train.Controls.Reverser);
        Find("sand").Press();
        Assert.True(train.Controls.Sander);
        Find("sand").Release();
        Assert.False(train.Controls.Sander);
    }

    [Fact]
    public void ALeverWithPositionsGoesOnWithAClick()
    {
        var cab = Make("""
            {"format":1,"controls":[
              {"part":"direction","kind":"lever","variable":"cab.reverser","positions":[0,1,-1],"turn":{"axis":"x","points":[[-1,-36],[0,-10],[1,14]]}},
              {"part":"power","kind":"lever","variable":"cab.combined_lever","positions":[0,1],"turn":{"axis":"x","points":[[-1,-40],[1,20]]}}]}
            """, out _, out var train);
        var (direction, power) = (cab.Controls[0], cab.Controls[1]);
        void Pull(Cab.Control lever, params double[] to)
        {
            lever.Press();
            foreach (var place in to) lever.MoveTo(place);
            lever.Release();
        }

        foreach (var expected in new[] { 1, -1, 0, 1 })
        {
            Pull(direction, train.Controls.Reverser + 0.02); // a click with a hand that is not quite still
            Assert.Equal(expected, train.Controls.Reverser);
        }
        Pull(direction, 0.5, 0.1);
        Assert.Equal(0, train.Controls.Reverser);
        // Pulled and put back is not a click.
        Pull(direction, 0.8, 0);
        Assert.Equal(0, train.Controls.Reverser);
        // One that goes everywhere does not jump.
        Pull(power);
        Assert.Equal(0, train.Controls.CombinedLever);
    }

    [Theory]
    [InlineData(-1, BrakeValvePosition.Release, 0)]
    [InlineData(0, BrakeValvePosition.Running, 0)]
    [InlineData(0.4, BrakeValvePosition.Service, 0.4)]
    [InlineData(1.2, BrakeValvePosition.Service, 1)]
    [InlineData(2, BrakeValvePosition.Emergency, 1)]
    public void TheBrakeValveIsOneLever(double lever, BrakeValvePosition position, double service)
    {
        var controls = new DriverControls { BrakeLever = lever };
        Assert.Equal((position, service), (controls.BrakeValve, controls.ServiceBrake));
        Assert.Equal(Math.Min(lever, position == BrakeValvePosition.Emergency ? 2 : 1), controls.BrakeLever);
    }

    [Fact]
    public void ScreensSpeakOtherLanguages()
    {
        var cab = CabDefinition.FromJson("""
            {"format":1,"screens":[{"part":"screen","id":"main","size":[100,100],"always":[{"type":"text","at":[0,0],"text":"Speed {loco.speed_kmh:0}"}],
              "pages":{"one":{"elements":[{"type":"text","at":[0,0],"text":"km/h"},{"type":"button","at":[0,0],"size":[9,9],"text":"Back","press":[{"page":"two"}]}]},"two":{}}}],
             "languages":{"de":{"Speed {loco.speed_kmh:0}":"Tempo {loco.speed_kmh:0}","Back":"Zurück"}}}
            """, strict: true);
        Assert.Empty(cab.Problems());
        string[] Texts(string? language) => new Cab(cab.In(language), Registry()).Screens.Single().Shown.Select(e => e.Text()).ToArray();
        Assert.Equal(["Tempo 80", "km/h", "Zurück"], Texts("de"));
        Assert.Equal(["two"], new Cab(cab.In("de"), Registry()).Definition.Screens[0].Pages.Keys.Skip(1));
        // English, and a language that nobody has translated
        Assert.Equal(["Speed 80", "km/h", "Back"], Texts(null));
        Assert.Equal(["Speed 80", "km/h", "Back"], Texts("cs"));

        var wrong = cab with { Languages = new() { ["German"] = [], ["cs"] = new() { ["Sped"] = "Rychlost" } } };
        Assert.Equal(2, wrong.Problems().Count);
    }

    private const string Screens = """
        {"format":1,"variables":[{"name":"wipers","max":2}],"screens":[{"part":"screen","id":"main","size":[100,100],"on":"cab.reverser != 0",
          "always":[{"type":"text","at":[0,0],"text":"{cab.screen.main.page:0}"}],
          "pages":{
            "one":{"keys":{"key_1":[{"page":"two"}],"key_2":[{"set":"cab.afb.speed_kmh","to":"cab.afb.speed_kmh + 10"}]},
              "elements":[{"type":"bar","at":[0,0],"size":[10,50],"value":"cab.combined_lever","max":"train.traction_force_max / 320000"},
                {"when":"cab.sander","at":[0,0],"type":"box","size":[5,5]},
                {"type":"button","at":[10,10],"size":[20,20],"press":[{"set":"cab.own.wipers","to":"(cab.own.wipers + 1) % 3"}]}]},
            "two":{"keys":{"key_1":[{"page":"one"}]}}}}]}
        """;

    [Fact]
    public void ScreensHavePagesAndButtonsThatDependOnThem()
    {
        var cab = Make(Screens, out var registry, out var train);
        Assert.Empty(cab.Problems);
        var screen = Assert.Single(cab.Screens);
        Assert.Empty(screen.Shown);
        void Click(string part) { var key = cab.Controls.Single(c => c.Definition.Part == part); key.Press(); key.Release(); }
        Click("key_1");
        Assert.Equal("one", screen.PageName);

        train.Controls.Reverser = 1;
        Assert.Equal(3, screen.Shown.Count());
        train.Controls.Sander = true;
        Assert.Equal(4, screen.Shown.Count());
        Assert.Equal(1, screen.Shown.Single(e => e.Definition is BarElement).Max(), 6);
        Click("key_2");
        Click("key_2");
        Assert.Equal(20, registry["cab.afb.speed_kmh"].Value, 6);

        screen.Press(50, 50);
        Assert.Null(screen.Pressed);
        for (var i = 0; i < 4; i++) screen.Press(15, 15);
        Assert.Equal(1, registry["cab.own.wipers"].Value);

        Click("key_1");
        Assert.Equal(("two", 1), (screen.PageName, registry["cab.screen.main.page"].Value));
        Assert.Equal("1", Assert.Single(screen.Shown).Text());
        Click("key_2");
        Assert.Equal(20, registry["cab.afb.speed_kmh"].Value, 6);
        // Others can turn the pages too, for example a tablet.
        registry["cab.screen.main.page"].TryWrite(0);
        Assert.Equal("one", screen.PageName);
    }

    [Fact]
    public void WhatThisVersionDoesNotKnowIsLeftOut()
    {
        var cab = Make("""
            {"format":1,"gauges":[{"part":"a","value":"loco.speed_kmh","turn":{"axis":"y","points":[[0,0],[1,1]]}},{"part":"b","value":"loco.temperature","turn":{"axis":"y","points":[[0,0],[1,1]]}}],
             "controls":[{"part":"c","kind":"switch","variable":"loco.speed_kmh"}],"lamps":[{"part":"d","on":"1 +"}]}
            """, out _, out _);
        Assert.Equal("a", Assert.Single(cab.Gauges).Definition.Part);
        Assert.Empty(cab.Controls);
        Assert.Equal(3, cab.Problems.Count);
        Assert.Contains("loco.temperature", string.Join("\n", cab.Problems));
    }

    [Theory]
    [InlineData("""{"format":1,"controls":[{"part":"a","kind":"lever","variable":"x"}]}""", "has to turn or slide")]
    [InlineData("""{"format":1,"controls":[{"part":"a","kind":"button","press":[{"page":"x"}]}]}""", "no page x")]
    [InlineData("""{"format":1,"controls":[{"part":"Lever 1","kind":"switch","variable":"x"}]}""", "names of parts")]
    [InlineData("""{"format":1,"gauges":[{"part":"a","value":"1","turn":{"axis":"x","points":[[1,0],[0,1]]}}]}""", "rising values")]
    [InlineData("""{"format":1,"lamps":[{"part":"a","on":"1","colour":"red"}]}""", "colours")]
    [InlineData("""{"format":1,"screens":[{"part":"a","id":"b","size":[9000,1],"pages":{"x":{}}}]}""", "between 16 and")]
    [InlineData("""{"format":1,"screens":[{"part":"a","id":"b","size":[90,90],"pages":{"x":{"elements":[{"type":"dial","at":[0,0],"radius":50,"value":"1","max":1000,"step":0.001}]}}}]}""", "too many lines")]
    [InlineData("""{"format":1,"tablet":{"at":[0,1]}}""", "tablet")]
    [InlineData("""{"format":1,"tablet":{"at":[0,-7,2.4],"lean":120}}""", "tablet")]
    public void ImpossibleCabsAreRefused(string json, string problem) =>
        Assert.Contains(problem, string.Join("\n", CabDefinition.FromJson(json, strict: true).Problems()));

    [Fact]
    public void ACabMaySayWhereATabletLies()
    {
        var cab = CabDefinition.FromJson("""{"format":1,"tablet":{"at":[-0.6,-7.9,2.49],"lean":14}}""", strict: true);
        Assert.Empty(cab.Problems());
        Assert.Equal((-7.9, 14, 0), (cab.Tablet!.At[1], cab.Tablet.Lean, cab.Tablet.Turn));
        Assert.Null(CabDefinition.FromJson("""{"format":1}""").Tablet);
    }

    [Fact]
    public void UnknownWordsAreOnlyRefusedByTheCheck()
    {
        const string json = """{"format":1,"smell":"diesel"}""";
        Assert.Throws<JsonException>(() => CabDefinition.FromJson(json, strict: true));
        Assert.Empty(CabDefinition.FromJson(json).Controls);
        Assert.Throws<JsonException>(() => CabDefinition.FromJson("""{"format":2}"""));
    }

    [Theory]
    [InlineData("lever", true)]
    [InlineData("lever.001", true)]
    [InlineData("lever_012", true)]
    [InlineData("lever_2", false)]
    [InlineData("lever_power", false)]
    public void CopiesInTheSecondCabAreTheSamePart(string node, bool expected) => Assert.Equal(expected, CabDefinition.IsPart(node, "lever"));

    [Fact]
    public void TheExampleInTheGuideWorks()
    {
        var guide = File.ReadAllText(Path.Combine(Repository.Root, "docs", "cab-format.md"));
        var definition = CabDefinition.FromJson(guide.Split("```json")[1].Split("```")[0], strict: true);
        Assert.Empty(definition.Problems());
        Assert.Empty(new Cab(definition, WorldVariables.Example()).Problems);
    }

    [Fact]
    public void StationsAreCalledByTheirNames()
    {
        var registry = WorldVariables.Example();
        Assert.Equal(("B", "B"), (registry["track.station.next.name"].Text, registry["track.stop.name"].Text));
        Assert.InRange(registry["track.station.next.distance"].Value, 900, 1100);
        Assert.False(registry["track.stop.name"].TryWrite(1));
    }

    [Fact]
    public void ThePlainCabWorks()
    {
        var definition = CabDefinition.FromJson(File.ReadAllText(Path.Combine(Repository.Root, "content", "cabs", "plain.json")), strict: true);
        Assert.Empty(definition.Problems());
        var cab = new Cab(definition, WorldVariables.Example());
        Assert.Empty(cab.Problems);
        foreach (var screen in cab.Screens) Assert.NotEmpty(screen.Shown);
    }
}
