using NanoVideo.Core.Graph;
using NanoVideo.Localization;

namespace NanoVideo.Graph.Tests;

[Collection(nameof(GraphLocalizationCollection))]
public sealed class GraphLocalizationTests : IDisposable
{
    private readonly string originalLanguage = LanguageCatalog.Current;

    [Theory]
    [InlineData("en-US")]
    [InlineData("ja-JP")]
    public void ConnectionDiagnosticsLocalizeBuiltInsWithoutRenamingUserData(string language)
    {
        var source = NodeCatalog.Create("Audio", 0, 0);
        var target = NodeCatalog.Create("Output", 200, 0);
        target = target with { Label = "保存", Ports = [target.Ports[0] with { Name = "取消" }] };
        var connection = new Connection(source.Id, "audio", target.Id, "layer");
        var graph = new NodeGraph([source, target], [connection]);
        LanguageCatalog.Use(language);
        var result = GraphCompiler.Inspect(graph);
        Assert.Equal(connection, Assert.Single(result.InvalidConnections));
        Assert.Equal(LanguageCatalog.Format("GraphConnectionTypeMismatch",
            LanguageCatalog.Get("NodeKindAudio"), LanguageCatalog.Get("AssetAudio"), "Audio",
            "保存", "取消", "Layer"), Assert.Single(result.Errors));
        Assert.Equal(LanguageCatalog.DefaultText("NodeKindAudio"), source.Label);
    }

    [Fact]
    public void NewGraphPortsUseTheCreationLanguageAndKeepTheirIdentityAcrossLanguageChanges()
    {
        LanguageCatalog.Use("en-US");
        var child = Subgraphs.Create("保存");
        var filter = EffectGraphs.Create(GraphKind.Filter, "取消");
        var childPorts = Subgraphs.Ports(child);
        var filterPorts = Subgraphs.Ports(filter);
        Assert.Equal(["Layer input", "Layer output"], childPorts.Select(port => port.Name));
        Assert.Equal(["Input picture", "Picture output"], filterPorts.Select(port => port.Name));

        LanguageCatalog.Use("ja-JP");
        Assert.Equal("保存", Subgraphs.Instance(child, 0, 0).Label);
        Assert.Equal(childPorts, Subgraphs.Ports(child));
        Assert.Equal(filterPorts, Subgraphs.Ports(EffectGraphs.Copy(filter, "保存")));
        Assert.Equal("A", filter.Graph.Nodes[0].Settings["Role"]);
        Assert.Equal("value", Assert.Single(filter.Graph.Connections).Input);
        Assert.NotNull(EffectGraphs.Compile<object>(filter, []));
    }

    [Fact]
    public void OnlyTheFirstCopyOfABuiltInTransitionTakesLocalizedNames()
    {
        LanguageCatalog.Use("en-US");
        var preset = TransitionPresets.All[0];
        var original = Subgraphs.Ports(preset);
        var copy = EffectGraphs.Copy(preset, "保存");
        var ports = Subgraphs.Ports(copy);
        Assert.Equal(original.Select(port => port.Id), ports.Select(port => port.Id));
        Assert.Equal(original.Select(port => LanguageCatalog.Get(TransitionPresets.PortId(preset, port)!)),
            ports.Select(port => port.Name));
        Assert.Equal("保存", copy.Name);

        LanguageCatalog.Use("ja-JP");
        var duplicate = EffectGraphs.Copy(copy, "取消");
        Assert.Equal(ports, Subgraphs.Ports(duplicate));
        Assert.Equal(copy.Graph.Nodes.Select(node => node.Label), duplicate.Graph.Nodes.Select(node => node.Label));
        Assert.Equal(original, Subgraphs.Ports(preset));
    }

    public void Dispose()
    {
        LanguageCatalog.Use(originalLanguage);
    }
}
