using Weltgleis.Core.Network;

namespace Weltgleis.Core.Tests.Network;

public class CatenaryTests
{
    /// <summary>Straight tracks running east, 600 m long, at the given distances south.</summary>
    private static CatenaryLayout Over(bool electrified, params double[] offsets)
    {
        var nodes = offsets.SelectMany((z, i) => new[] { new NodeData(2 * i + 1, 0, z), new NodeData(2 * i + 2, 600, z) });
        var ways = offsets.Select((_, i) => new WayData { Id = i + 1, Nodes = [2 * i + 1, 2 * i + 2], Electrified = electrified });
        return Catenary.Build(new TrackGraph(new NetworkData
        {
            Format = 1,
            Name = "Test",
            Attribution = "none",
            OriginLatitude = 0,
            OriginLongitude = 0,
            From = "A",
            To = "B",
            Nodes = nodes.ToArray(),
            Ways = ways.ToArray(),
            Stations = [],
        }));
    }

    [Fact]
    public void SingleTrackGetsMastsBesideItAndWiresAboveIt()
    {
        var layout = Over(true, 0);
        Assert.InRange(layout.Masts.Count, 10, 14);
        Assert.All(layout.Masts, m => Assert.Equal(Catenary.MastOffset, Math.Abs(m.From.Z), 6));
        var xs = layout.Masts.Select(m => m.From.X).Order().ToList();
        Assert.All(xs.Zip(xs.Skip(1)), pair => Assert.InRange(pair.Second - pair.First, 20, Catenary.Spacing + 10));
        Assert.Equal(Catenary.ContactHeight, layout.Wires.Min(w => w.From.Y), 6);
        Assert.Equal(600, layout.Wires.Max(w => Math.Max(w.From.X, w.To.X)), 6); // a chain may run either way
    }

    [Fact]
    public void ParallelTracksShareAPortalWithoutMastsBetweenThem()
    {
        var layout = Over(true, 0, 4, 8);
        Assert.All(layout.Masts, m => Assert.True(
            m.From.Z <= -Catenary.MastClearance || m.From.Z >= 8 + Catenary.MastClearance, $"Mast at z = {m.From.Z}"));
        Assert.Contains(layout.Beams, b => Math.Abs(b.To.Z - b.From.Z) > 10);
        // Two masts per portal, not one per track.
        Assert.InRange(layout.Masts.Count, 20, 28);
        // Every track has its own wires.
        foreach (var z in new[] { 0, 4, 8 })
            Assert.Contains(layout.Wires, w => Math.Abs(w.From.Z - z) < 0.3 && w.From.X > 300);
    }

    [Fact]
    public void TrackWithoutElectrificationStaysBare()
    {
        var layout = Over(false, 0);
        Assert.Empty(layout.Masts);
        Assert.Empty(layout.Wires);
    }
}
