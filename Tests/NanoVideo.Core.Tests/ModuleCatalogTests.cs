using NanoVideo.Core.Graph;

namespace NanoVideo.Core.Tests;

public sealed class ModuleCatalogTests
{
    [Fact]
    public void RegistrationsAreLocalOrderedAndIdentifyBothOwnersOfDuplicates()
    {
        var first = new ModuleCatalog<string, string>(value => value, ("A", ["Left", "Right"]));
        var other = new ModuleCatalog<string, string>(value => value, ("B", ["Left"]));
        Assert.Equal(["Left", "Right"], first.All);
        Assert.False(other.TryGet("Right", out _));
        var error = Assert.Throws<InvalidOperationException>(() =>
            new ModuleCatalog<string, string>(value => value, ("One", ["Left"]), ("Two", ["Left"])));
        Assert.Contains("One", error.Message);
        Assert.Contains("Two", error.Message);
        Assert.Contains("Left", error.Message);
    }

    [Fact]
    public void SchedulingUsesOnlyTheSuppliedEdgesAndReportsTheExactCycle()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var c = Guid.NewGuid();
        var nodes = new Dictionary<Guid, int> { [c] = 3, [b] = 2, [a] = 1 };
        Connection[] edges = [new(a, "out", b, "in"), new(b, "out", c, "in")];
        var invalid = new HashSet<Connection>();
        var cycles = new List<Connection>();
        Assert.Equal([1, 2, 3], GraphSchedule.Order(nodes, edges, invalid, cycles.Add));
        Assert.True(GraphSchedule.Reachable(b, edges.ToLookup(e => e.To)).SetEquals([a, b]));
        var back = new Connection(b, "out", a, "in");
        GraphSchedule.Order(nodes, [.. edges, back], invalid, cycles.Add);
        Assert.Single(cycles);
        Assert.True(invalid.SetEquals([edges[0], back]));
    }
}
