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
    public void TwoTracksUnderOneRoadAreOneLevelCrossing()
    {
        // Two tracks run north, 7 m apart; a road crosses both and a path without a track node does not count.
        const string crossing = """
            { "elements": [
              { "type": "way", "id": 1, "nodes": [1, 2, 3], "tags": { "railway": "rail" },
                "geometry": [ { "lat": -0.001, "lon": 0 }, { "lat": 0, "lon": 0 }, { "lat": 0.001, "lon": 0 } ] },
              { "type": "way", "id": 2, "nodes": [4, 5, 6], "tags": { "railway": "rail" },
                "geometry": [ { "lat": -0.001, "lon": 0.00006 }, { "lat": 0, "lon": 0.00006 }, { "lat": 0.001, "lon": 0.00006 } ] },
              { "type": "node", "id": 2, "lat": 0, "lon": 0, "tags": { "railway": "level_crossing", "crossing:barrier": "half" } },
              { "type": "node", "id": 5, "lat": 0, "lon": 0.00006, "tags": { "railway": "level_crossing" } },
              { "type": "node", "id": 9, "lat": 0.0005, "lon": 0.001, "tags": { "railway": "level_crossing" } },
              { "type": "way", "id": 3, "nodes": [7, 2, 5, 8], "tags": { "highway": "residential", "width": "6" },
                "geometry": [ { "lat": 0, "lon": -0.002 }, { "lat": 0, "lon": 0 }, { "lat": 0, "lon": 0.00006 }, { "lat": 0, "lon": 0.0002 } ] }
            ] }
            """;
        var found = Assert.Single(OsmImporter.Import(crossing, "Test", "A", "A").Crossings!);
        Assert.Equal([2L, 5L], found.Nodes);
        Assert.Equal("half", found.Barrier);
        Assert.True(found.Lights && found.Crosses);
        Assert.Equal(6, found.Width);
        // 45 m beyond the western track, and in the east only as far as the road is on the map.
        var length = found.Road.Zip(found.Road.Skip(1), (a, b) => Math.Abs(b[0] - a[0])).Sum();
        Assert.Equal(45 + 22.2, length, 0.5);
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
