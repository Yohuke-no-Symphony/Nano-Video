using VisualMusic.Core.Graph;

namespace VisualMusic.Graph.Tests;

public sealed class EffectGraphTests
{
    [Fact]
    public void IndependentTransitionFilesKeepPortsButDoNotShareShaderScriptsOrSettings()
    {
        var original = TransitionPresets.All[0];
        var first = EffectGraphs.Create(GraphKind.Transition, "渐变 A");
        var second = EffectGraphs.Create(GraphKind.Transition, "渐变 B");
        Assert.Equal(Subgraphs.Ports(original), Subgraphs.Ports(first));
        var shader = first.Graph.Nodes.Single(n => n.Kind == "Shader");
        Assert.NotNull(shader.ScriptId);
        Assert.NotEqual(shader.ScriptId, second.Graph.Nodes.Single(n => n.Kind == "Shader").ScriptId);
        var input = first.Graph.Nodes.First();
        input.Settings["Role"] = "B";
        Assert.Equal("A", original.Graph.Nodes.First().Settings["Role"]);
        Assert.Equal("A", second.Graph.Nodes.First().Settings["Role"]);
    }

    [Fact]
    public void EveryPresetHasIndependentPublicInputsAndCompiles()
    {
        var presets = TransitionPresets.All;
        Assert.Equal(30, presets.Select(graph => graph.Id).Distinct().Count());
        Assert.Equal(3, presets.GroupBy(graph => graph.Category).Count());
        Assert.All(presets.GroupBy(graph => graph.Category), group => Assert.Equal(10, group.Count()));
        foreach (var preset in presets)
        {
            Assert.Equal(GraphKind.Transition, preset.Kind);
            Assert.Equal(["A", "B", "Progress"], preset.Graph.Nodes.Where(n => n.Settings.ContainsKey("Role"))
                .Select(n => n.Settings["Role"]));
            Assert.Single(EffectGraphs.Compile<object>(preset, []).Nodes, node => node.Kind == "Shader");
        }
    }
}
