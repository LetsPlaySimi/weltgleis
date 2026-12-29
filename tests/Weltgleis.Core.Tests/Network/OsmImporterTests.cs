using Weltgleis.Geo;

namespace Weltgleis.Core.Tests.Network;

public class OsmImporterTests
{
    private const string Json = """
        { "elements": [
          { "type": "way", "id": 7, "nodes": [1, 2],
            "geometry": [ { "lat": 51.0, "lon": 6.0 }, { "lat": 51.001, "lon": 6.0 } ],
            "tags": { "railway": "rail", "maxspeed": "90", "maxspeed:backward": "36", "electrified": "contact_line",
                      "bridge": "yes", "service": "siding", "railway:preferred_direction": "backward" } },
          { "type": "node", "id": 2, "lat": 51.001, "lon": 6.0, "tags": { "railway": "switch" } },
          { "type": "node", "id": 9, "lat": 51.0, "lon": 6.0, "tags": { "railway": "station", "name": "A" } }
        ] }
        """;

    [Fact]
    public void ReadsGeometryTagsSwitchesAndStations()
    {
        var data = OsmImporter.Import(Json, "Test", "A", "A");
        var way = Assert.Single(data.Ways);
        Assert.Equal(25, way.SpeedForward, 3);
        Assert.Equal(10, way.SpeedBackward, 3);
        Assert.True(way.Electrified && way.Bridge && way.Service);
        Assert.False(way.Tunnel);
        Assert.Equal(-1, way.Direction);
        Assert.True(data.Nodes.Single(n => n.Id == 2).Switch);
        Assert.Equal("A", Assert.Single(data.Stations).Name);
        // 0.001 degrees of latitude are 111 m, and north is -Z.
        Assert.Equal(-111.2, data.Nodes[1].Z - data.Nodes[0].Z, 1);
    }

    [Fact]
    public void ReadsSignalsWithTheDirectionTheyAreMeantFor()
    {
        const string signals = """
            { "elements": [
              { "type": "way", "id": 7, "nodes": [1, 2, 3],
                "geometry": [ { "lat": 51.0, "lon": 6.0 }, { "lat": 51.001, "lon": 6.0 }, { "lat": 51.002, "lon": 6.0 } ],
                "tags": { "railway": "rail" } },
              { "type": "node", "id": 2, "lat": 51.001, "lon": 6.0, "tags": { "railway": "signal", "ref": "N1",
                "railway:signal:direction": "backward", "railway:signal:main": "DE-ESO:hp", "railway:signal:position": "left" } },
              { "type": "node", "id": 3, "lat": 51.002, "lon": 6.0, "tags": { "railway": "signal" } }
            ] }
            """;
        var signal = Assert.Single(OsmImporter.Import(signals, "Test", "A", "A").Signals!);
        Assert.Equal("N1", signal.Ref);
        Assert.Equal("DE-ESO:hp", signal.Tags["main"]);
        Assert.False(signal.Tags.ContainsKey("direction"));
        // Left of the way is right of a train running against it.
        Assert.Equal("right", signal.Tags["position"]);
        // Against the way, which runs north: the signal is meant for trains heading south (+Z).
        Assert.Equal(1, signal.Dz, 3);
        Assert.Equal(0, signal.Dx, 3);
    }
}
