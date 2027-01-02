using System.Text.Json;
using Weltgleis.Core.Interface;
using Weltgleis.Core.Protection;

namespace Weltgleis.Core.Tests.Interface;

public class InterfaceSettingsTests
{
    [Fact]
    public void WhatIsStoredComesBack()
    {
        var settings = new InterfaceSettings { Appearance = Appearance.Dark, LastRoute = "moenchengladbach-duesseldorf", Protection = ProtectionLevel.Vigilance };
        var json = settings.ToJson();
        Assert.Contains("\"dark\"", json);
        Assert.Equal(settings, InterfaceSettings.FromJson(json));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{ "lastRoute": null, "somethingNewer": 3 }""")]
    public void WhatAFileLeavesOutKeepsItsUsualValue(string json)
    {
        Assert.Equal(new InterfaceSettings { Appearance = Appearance.Light, LastRoute = "" }, InterfaceSettings.FromJson(json));
    }

    [Fact]
    public void NonsenseIsRefused() => Assert.Throws<JsonException>(() => InterfaceSettings.FromJson("""{ "appearance": "pink" }"""));
}
