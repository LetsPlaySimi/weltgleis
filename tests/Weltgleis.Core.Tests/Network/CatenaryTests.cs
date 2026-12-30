using Weltgleis.Core.Network;

namespace Weltgleis.Core.Tests.Network;

public class CatenaryTests
{
    /// <summary>Straight tracks running east, 600 m long, at the given distances south.</summary>
    private static TrackGraph Tracks(bool electrified, params double[] offsets)
    {
        var nodes = offsets.SelectMany((z, i) => new[] { new NodeData(2 * i + 1, 0, z), new NodeData(2 * i + 2, 600, z) });
        var ways = offsets.Select((_, i) => new WayData { Id = i + 1, Nodes = [2 * i + 1, 2 * i + 2], Electrified = electrified });
        return new TrackGraph(new NetworkData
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
        });
    }

    private static CatenaryLayout Over(bool electrified, params double[] offsets) => Catenary.Build(Tracks(electrified, offsets));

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
    public void ArmsReachFromTheMastsAndPortalsToTheWires()
    {
        foreach (var offsets in new double[][] { [0], [0, 4, 8] })
        {
            var layout = Over(true, offsets);
            Assert.Equal(layout.Masts.Count, layout.Stands.Count);
            Assert.All(layout.Masts.Zip(layout.Stands), m => Assert.Equal((m.First.From.X, m.First.From.Z), (m.Second.At.X, m.Second.At.Z)));
            Assert.NotEmpty(layout.Arms);
            Assert.Equal(offsets.Length > 1, layout.Portals.Count > 0);
            foreach (var arm in layout.Arms)
            {
                var right = new Point(-arm.Forward.Z, arm.Forward.X);
                // The wire has a corner exactly where the arm holds it.
                var held = arm.At + right * arm.Stagger;
                Assert.Contains(layout.Wires, w => new[] { w.From, w.To }.Any(p =>
                    new Point(p.X - held.X, p.Z - held.Z).Length < 1e-6 && Math.Abs(p.Y - Catenary.ContactHeight) < 1e-6));
                var root = arm.At + right * arm.Root;
                Assert.Equal(offsets.Length > 1, arm.Hanging);
                if (arm.Hanging) Assert.Contains(layout.Portals, p => Math.Abs(p.From.X - root.X) < 0.5
                    && root.Z > Math.Min(p.From.Z, p.To.Z) && root.Z < Math.Max(p.From.Z, p.To.Z));
                else Assert.Contains(layout.Stands, m => (m.At - root).Length < 1e-6);
            }
        }
    }

    [Fact]
    public void EveryTrackKnowsHowFarItsNeighboursAre()
    {
        var graph = Tracks(true, 0, 4, 9);
        var spacing = new TrackSpacing(graph);
        foreach (var chain in graph.Chains())
        {
            var z = graph[chain[0]].Z;
            var east = graph[chain[^1]].X > graph[chain[0]].X;
            // Going east, south is on the right.
            var (north, south) = z switch { 0 => (double.PositiveInfinity, 4.0), 4 => (4, 5), _ => (5, double.PositiveInfinity) };
            Assert.All(spacing.Along(chain, 6), s => Assert.Equal(east ? (north, south) : (south, north), (Math.Round(s.Left, 6), Math.Round(s.Right, 6))));
        }
        Assert.All(spacing.Along(graph.Chains().First(), 3), s => Assert.Equal((double.PositiveInfinity, double.PositiveInfinity), s));
    }

    [Fact]
    public void TrackWithoutElectrificationStaysBare()
    {
        var layout = Over(false, 0);
        Assert.Empty(layout.Masts);
        Assert.Empty(layout.Wires);
    }
}
