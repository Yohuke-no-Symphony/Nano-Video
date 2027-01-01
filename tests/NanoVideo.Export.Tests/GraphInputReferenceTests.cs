using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;
using NanoVideo.Timeline;

namespace NanoVideo.Export.Tests;

public sealed class GraphInputReferenceTests
{
    [Fact]
    public void AReferencedPortCanBeRenamedOrMovedButRebindingIsRequiredBeforeRemoval()
    {
        var graph = EffectGraphs.Create(GraphKind.Filter, "Filter");
        var input = Subgraphs.Port(true, "First", "Number", 0, 0, .38);
        var next = Subgraphs.Port(true, "Next", "Number", 0, 0, .7);
        graph = graph with { Graph = graph.Graph with { Nodes = [.. graph.Graph.Nodes, input, next] } };
        var key = input.Id.ToString("N");
        var effect = new EffectInstance(Guid.NewGuid(), graph.Id)
        {
            Drivers = new() { [key] = [new(Guid.NewGuid(), DriverOperation.Add) { Value = new(.1) }] },
            Bakes = new() { [key] = [new(new(0, 1), [new(key, [new(0, .6), new(1, .7)])])] }
        };
        var source = new PropertyReference(effect.Id, key);
        var owner = new Clip(Guid.NewGuid(), "Target", ClipKind.Shape, 0, 4)
        {
            Effects = [effect], Shape = new(),
            Drivers = new() { ["Opacity"] = [new(Guid.NewGuid(), DriverOperation.Replace) { Source = source }] }
        };
        var sequence = new TimelineSequence
        {
            Tracks = [new(Guid.NewGuid(), "Video", TrackKind.Standard) { Clips = [owner] }],
            Parameters = [new(Guid.NewGuid(), "Intensity", new(source))]
        };
        var document = ProjectDocument.CreateDefault("Shot") with
        {
            Graphs = [graph], Sequence = sequence, TimelineName = "Shot"
        };
        var reordered = GraphBlackboard.Move(graph.Graph, input.Id, 1);
        Assert.Contains("Shot / Video / Target", Assert.Single(GraphInputReferences.InstancePaths(document, graph.Id)));
        var changed = GraphEdits.Replace(document, graph.Id, reordered);
        Assert.Same(sequence, changed.Sequence);
        var removed = GraphBlackboard.Remove(reordered, input.Id);
        var problem = Assert.Throws<InvalidOperationException>(() => GraphEdits.Replace(changed, graph.Id, removed));
        Assert.Contains("Target", problem.Message);
        Assert.Contains("Intensity", problem.Message);
        var moved = GraphInputReferences.Rebind(changed, graph.Id, input.Id, next.Id);
        var final = GraphEdits.Replace(moved, graph.Id, removed);
        var updated = final.Sequence.Tracks[0].Clips[0];
        var target = next.Id.ToString("N");
        Assert.False(EffectInputs.HasOverride(updated.Effects[0], input.Id));
        Assert.True(EffectInputs.HasOverride(updated.Effects[0], next.Id));
        Assert.Equal(target, updated.Effects[0].Bakes[target][0].Channels[0].Property);
        Assert.Equal(target, updated.Drivers["Opacity"][0].Source!.Value.Property);
        Assert.Equal(target, final.Sequence.Parameters[0].Address.Target.Property);
        Assert.True(EffectInputs.HasOverride(effect, input.Id));
        var conflict = EffectInputs.SetNumber(document, effect.Id, next.Id, .1);
        Assert.Throws<InvalidOperationException>(() => GraphInputReferences.Rebind(conflict, graph.Id, input.Id, next.Id));

        var child = Guid.NewGuid();
        var host = new Clip(Guid.NewGuid(), "Title card", ClipKind.Composition, 0, 4)
        {
            CompositionId = child, PropertyOverrides = [new(new(source)) { Value = new(.27) }]
        };
        var track = new Track(Guid.NewGuid(), "Composition", TrackKind.Standard) { Clips = [host] };
        var outer = new TimelineDocument(Guid.NewGuid(), "Reference", "Assets/Reference.nvtimeline", 320, 180, new(30))
        {
            Sequence = new()
            {
                Tracks = [track],
                Parameters = [new(Guid.NewGuid(), "Nested strength", new(source, host.Id))]
            }
        };
        var unrelated = new TimelineDocument(Guid.NewGuid(), "Independent", "Assets/Independent.nvtimeline", 320, 180, new(30));
        var project = document with { TimelineId = child, Timelines = [outer, unrelated] };
        var paths = GraphInputReferences.Inspect(project, graph.Id, input.Id);
        Assert.Contains("Reference / Nested strength", paths);
        Assert.Contains("Reference / Title card", paths);
        var rewired = GraphInputReferences.Rebind(project, graph.Id, input.Id, next.Id);
        var parent = rewired.Timelines.Single(item => item.Id == outer.Id);
        Assert.Same(unrelated, rewired.Timelines[1]);
        var parameter = Assert.Single(parent.Sequence.Parameters);
        Assert.Equal(target, parameter.Address.Target.Property);
        Assert.Equal(host.Id, Assert.Single(parameter.Address.InstancePath));
        var value = Assert.Single(parent.Sequence.Tracks[0].Clips[0].PropertyOverrides);
        Assert.Equal(target, value.Address.Target.Property);
        Assert.Equal(.27, value.Value!.Value.Scalar);
        Assert.Equal(key, Assert.Single(host.PropertyOverrides).Address.Target.Property);
        var locked = outer with { Sequence = outer.Sequence with { Tracks = [track with { Locked = true }] } };
        Assert.Throws<InvalidOperationException>(() => GraphInputReferences.Rebind(project with
        {
            Timelines = [locked, unrelated]
        }, graph.Id, input.Id, next.Id));
    }
}
