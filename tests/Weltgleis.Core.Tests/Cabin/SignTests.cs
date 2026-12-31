using Weltgleis.Core.Cabin;
using Weltgleis.Core.Simulation;
using Weltgleis.Core.Variables;
using Weltgleis.Geo.Trains;

namespace Weltgleis.Core.Tests.Cabin;

public class SignTests
{
    private static readonly VehicleSign Good = new()
    {
        Part = "sign_front",
        Size = [160, 20],
        Dots = true,
        Colour = "#ffb020",
        Texts = [new() { At = [2, 16], Text = "{train.line}" }, new() { At = [44, 16], Text = "{train.destination}", Width = 114, Colour = "#ffffff" }],
    };

    private static VariableRegistry Registry(TrainService service, Func<string> last)
    {
        var registry = new VariableRegistry();
        service.Register(registry, last);
        return registry;
    }

    [Fact]
    public void ShowsLineAndDestinationInTheirColours()
    {
        var sign = new Sign(Good, Registry(new("RE6"), () => "Westerland (Sylt)"));
        Assert.Equal([("RE6", "#ffb020"), ("Westerland (Sylt)", "#ffffff")], sign.Lines.Select(l => (l.Text, l.Colour)));
    }

    [Fact]
    public void ChangesOnlyWhenTheRouteDoes()
    {
        var last = "Husum";
        var sign = new Sign(Good, Registry(new("RE6"), () => last));
        Assert.False(sign.Update());
        last = "Niebüll";
        Assert.True(sign.Update());
        Assert.Equal("Niebüll", sign.Lines[1].Text);
    }

    [Fact]
    public void WhatThePlayerWritesComesBeforeTheLastStation() =>
        Assert.Equal("Not in service", new Sign(Good, Registry(new("", "Not in service"), () => "Husum")).Lines.Single().Text);

    [Fact]
    public void ATextCanDependOnAFormula()
    {
        var sign = Good with { Texts = [new() { At = [0, 16], Text = "Yes", When = "1 > 0" }, new() { At = [0, 16], Text = "No", When = "1 < 0" }] };
        Assert.Equal(["Yes"], new Sign(sign, new()).Lines.Select(l => l.Text));
    }

    [Fact]
    public void AnUnknownVariableIsAnError() =>
        Assert.Throws<CabException>(() => new Sign(Good with { Texts = [new() { At = [0, 16], Text = "{train.colour}" }] }, new()));

    [Theory]
    [InlineData("sign_front", 0, false, true)]
    [InlineData("sign_rear", 0, false, false)]
    [InlineData("sign_front", 0, true, false)]
    [InlineData("sign_rear", 0, true, true)]
    [InlineData("sign_front", 1, false, false)]
    [InlineData("sign_rear", 1, true, false)]
    [InlineData("sign_front", 2, true, true)]
    [InlineData("sign_rear", 2, false, true)]
    [InlineData("sign_side", 1, false, true)]
    public void SignsAtCoupledEndsAreDark(string part, int place, bool turned, bool lit) => Assert.Equal(lit, Sign.IsLit(part, place, 3, turned));

    [Fact]
    public void BothEndsOfASingleVehicleAreLit() => Assert.True(Sign.IsLit("sign_front", 0, 1, false) && Sign.IsLit("sign_rear", 0, 1, false));

    [Fact]
    public void AGoodSignHasNoProblems() => Assert.Empty(VehicleSign.Problems([Good, Good with { Part = "sign_side", Dots = false, Size = [2048, 512] }]));

    [Fact]
    public void MistakesAreFound()
    {
        foreach (var wrong in new[]
                 {
                     Good with { Part = "display" }, Good with { Part = "sign_side_001" }, Good with { Size = [160] }, Good with { Size = [600, 20] }, Good with { Colour = "yellow" },
                     Good with { Texts = [] }, Good with { Texts = [new() { At = [2], Text = "" }] }, Good with { Texts = [new() { At = [2, 16], Text = "", Width = 0 }] },
                 })
            Assert.Single(VehicleSign.Problems([wrong]));
        Assert.Single(VehicleSign.Problems([Good, Good]));
    }

    [Fact]
    public void SignsAreReadFromTheVehicle()
    {
        var info = VehicleInfo.FromJson("""{"format":1,"id":"a","name":"A","kind":"coach","authors":[],"license":"","signs":[{"part":"sign_side","size":[96,16],"dots":true,"texts":[{"at":[48,14],"text":"{train.line}","align":"centre","width":90}]}]}""", strict: true);
        var sign = Assert.Single(info.Signs);
        Assert.Equal((TextAlign.Centre, 90.0, 16.0, "#ffffff"), (sign.Texts[0].Align, sign.Texts[0].Width, sign.Texts[0].Size, sign.Colour));
        Assert.Empty(VehicleSign.Problems(info.Signs));
    }

    [Fact]
    public void ServiceIsTidiedUp() => Assert.Equal(new("RE6", "Westerland"), new TrainService(" RE6\n", "\tWesterland ").Tidy());

    [Fact]
    public void ServiceIsNotTooLong() => Assert.Equal(TrainService.LongestLine, new TrainService(new string('x', 100)).Tidy().Line.Length);
}
