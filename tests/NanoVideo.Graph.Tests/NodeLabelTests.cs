using NanoVideo.Localization;

namespace NanoVideo.Graph.Tests;

[Collection(nameof(GraphLocalizationCollection))]
public sealed class NodeLabelTests : IDisposable
{
    private readonly string originalLanguage = LanguageCatalog.Current;

    [Fact]
    public void BuiltInNamesStayStableWhileTheDisplayedLabelsFollowTheLanguage()
    {
        foreach (var pack in LanguageCatalog.Packs)
        {
            LanguageCatalog.Use(pack.LanguageID);
            foreach (var (kind, name) in NodeCatalog.Kinds)
            {
                var node = NodeCatalog.Create(kind, 0, 0);
                var titleId = NodeLabels.KindId(kind);
                Assert.Equal(titleId, NodeLabels.TitleId(node));
                Assert.Equal(LanguageCatalog.DefaultText(titleId), name);
                Assert.Equal(name, node.Label);
                Assert.Equal(pack.Strings[titleId], NodeLabels.Title(node));
                foreach (var (key, operation) in NodeInputs.Operations(kind))
                {
                    var operationId = NodeLabels.OperationId(kind, key);
                    Assert.Equal(LanguageCatalog.DefaultText(operationId), operation);
                    Assert.NotEmpty(pack.Strings[operationId]);
                }
                foreach (var port in node.Ports)
                {
                    if (kind is "Code" or "Draw")
                    {
                        Assert.Null(NodeLabels.PortId(node, port));
                        Assert.Equal(port.Name, NodeLabels.Port(node, port));
                        continue;
                    }
                    var portId = Assert.IsType<string>(NodeLabels.PortId(node, port));
                    Assert.Equal(LanguageCatalog.DefaultText(portId), port.Name);
                    Assert.Equal(pack.Strings[portId], NodeLabels.Port(node, port));
                }
            }
        }
    }

    [Fact]
    public void DirectionTypeAndOriginalNameIdentifyThePortWithinItsNode()
    {
        LanguageCatalog.Use("en-US");
        var node = NodeCatalog.Create("Number", 0, 0);
        var input = Assert.Single(node.Ports, p => !p.IsOutput);
        var output = Assert.Single(node.Ports, p => p.IsOutput);
        Assert.Equal(input.Id, output.Id);
        Assert.Equal("SequenceValue", NodeLabels.PortId(node, input));
        Assert.Equal("PortResult", NodeLabels.PortId(node, output));
        Assert.Null(NodeLabels.PortId(node, input with { IsOutput = true }));
        Assert.Null(NodeLabels.PortId(node, input with { Type = "Series" }));
        Assert.Null(NodeLabels.PortId(node, input with { Id = "custom" }));
        var renamed = input with { Name = "图层" };
        Assert.Null(NodeLabels.PortId(node, renamed));
        Assert.Equal(renamed.Name, NodeLabels.Port(node, renamed));
        Assert.Null(NodeLabels.TitleId(node with { Label = "图层" }));
        Assert.Null(NodeLabels.TitleId(node with { ScriptId = Guid.NewGuid() }));
        foreach (var kind in new[] { "Code", "Draw", "Subgraph", "GraphInput", "GraphOutput", "Unknown" })
        {
            Assert.Null(NodeLabels.PortId(node with { Kind = kind }, input));
        }
    }

    [Fact]
    public void RegisteredShaderKeepsItsScriptNameAndLocalizesOnlyUnchangedSockets()
    {
        LanguageCatalog.Use("ja-JP");
        var shader = NodeCatalog.Create("Shader", 0, 0) with { ScriptId = Guid.NewGuid() };
        Assert.Null(NodeLabels.TitleId(shader));
        var progress = Assert.Single(shader.Ports, p => p.Id == "progress");
        Assert.Equal("PortTransitionProgress", NodeLabels.PortId(shader, progress));
        Assert.Equal(LanguageCatalog.Get("PortTransitionProgress"), NodeLabels.Port(shader, progress));
        Assert.Equal("保存", NodeLabels.Port(shader, progress with { Name = "保存" }));
    }

    [Theory]
    [InlineData("For", "NodeLoopNameDefault", "循环")]
    [InlineData("LoopInput", "NodeLoopNameDefault", "循环")]
    [InlineData("SetVariable", "NodeVariableNameDefault", "变量")]
    [InlineData("GetVariable", "NodeVariableNameDefault", "变量")]
    public void ImplicitNamesUseStableBindingKeysAndExplicitNamesStayUserData(string kind, string id, string original)
    {
        LanguageCatalog.Use("en-US");
        var node = NodeCatalog.Create(kind, 0, 0);
        Assert.Equal(id, NodeLabels.VariableId(node));
        Assert.Equal(original, NodeInputs.Name(node));
        node.Settings["Name"] = "  ";
        Assert.Equal(id, NodeLabels.VariableId(node));
        Assert.Equal(original, NodeInputs.Name(node));
        node.Settings["Name"] = $" {original} ";
        Assert.Null(NodeLabels.VariableId(node));
        Assert.Equal(original, NodeInputs.Name(node));
        Assert.Null(NodeLabels.VariableId(NodeCatalog.Create("Number", 0, 0)));
    }

    public void Dispose()
    {
        LanguageCatalog.Use(originalLanguage);
    }
}
