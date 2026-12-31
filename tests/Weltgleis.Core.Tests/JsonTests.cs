using System.Text.Json;
using Weltgleis.Core.Vehicles;

namespace Weltgleis.Core.Tests;

public class JsonTests
{
    /// <summary>The generator of System.Text.Json 10 forgot the usual values of "init" properties without a word.</summary>
    [Fact]
    public void WhatAFileLeavesOutKeepsItsUsualValue()
    {
        var drive = JsonSerializer.Deserialize("""
            { "MaxTractiveForce": 1, "MaxPower": 1, "MaxDynamicBrakeForce": 1, "MaxDynamicBrakePower": 1, "ForceRampRate": 1, "MaxSpeed": 1 }
            """, CoreJson.Default.Options.Of<Drive>());
        Assert.True(drive!.NeedsCatenary);
    }
}
