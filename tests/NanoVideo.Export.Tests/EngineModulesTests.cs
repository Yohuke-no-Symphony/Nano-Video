using NanoVideo.Application.Projects;
using NanoVideo.Core;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Export.Tests;

public sealed class EngineModulesTests
{
    [Fact]
    public void DefaultsRequireMatchingImplementationsWithoutWritingProjectCode()
    {
        var modules = EngineModules.LoadDefaults();
        Assert.Same(modules, EngineModules.LoadDefaults());
        Assert.Equal(33, modules.Presets.Count);
        Assert.Equal(ComponentCatalog.All, modules.Components);
        var document = ProjectDocument.CreateDefault("Default");
        Assert.Empty(document.Graphs);
        Assert.Empty(document.Scripts);
        var bars = modules.CreateNode("GroupedBars", 0, 0);
        Assert.Equal(NodeCatalog.Create(bars.Kind, 0, 0).Ports, bars.Ports);
        var partial = new ModuleCatalog<string, MusicRenderer>(renderer => renderer.Definition.Kind,
            ("Incomplete", modules.Music.All.Where(renderer => renderer.Definition.Kind != bars.Kind)));
        var missing = Assert.Throws<InvalidOperationException>(() =>
            new EngineModules(modules.Nodes, modules.Components, modules.Presets, partial));
        Assert.Contains(bars.Kind, missing.Message);
        var preset = modules.Presets.First();
        var local = preset with { Name = "Project" };
        Assert.Same(local, modules.Resolve(document with { Graphs = [local] }, preset.Id));
        Assert.Same(preset, modules.Resolve(document, preset.Id));
    }

    [Fact]
    public async Task TwoModulesCanRenderTheSameGraphIndependently()
    {
        var defaults = EngineModules.LoadDefaults();
        const string KIND = "TestCanvas";
        var visual = new MusicVisual(KIND, "Tests");
        EngineModules WithColor(SKColor color) => defaults.WithMusic("Test",
            new MusicRenderer(visual, (canvas, _) => canvas.Clear(color)));
        var red = WithColor(SKColors.Red);
        var blue = WithColor(SKColors.Blue);
        Assert.False(defaults.Nodes.ContainsKey(KIND));
        var node = red.CreateNode(KIND, 0, 0);
        var output = Subgraphs.Port(false, "Output", "Layer", 100, 0);
        var graph = new GraphAsset(Guid.NewGuid(), "Test", new([node, output],
            [new(node.Id, "layer", output.Id, "value")])) { Kind = GraphKind.Generator };
        var track = new Track(Guid.NewGuid(), "Video", TrackKind.Standard)
        {
            Clips = [new(Guid.NewGuid(), "Layer", ClipKind.Effect, 0, 1) { Generator = new(Guid.NewGuid(), graph.Id) }]
        };
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var file = new ProjectFile(Path.Combine(directory.FullName, "Test.nvproj"), new("Test", 64, 36, new(24))
            {
                Sequence = new() { Tracks = [track] }, Graphs = [graph]
            });
            async Task<SKColor> Sample(EngineModules modules)
            {
                using IFrameSession session = await FramePipeline.LoadAsync(file, default, modules: modules);
                using var bitmap = new SKBitmap(64, 36);
                using var canvas = new SKCanvas(bitmap);
                var draw = await session.EvaluateAsync(new(0, new(24)), default);
                draw(canvas);
                return bitmap.GetPixel(32, 18);
            }
            Assert.Equal(SKColors.Red, await Sample(red));
            Assert.Equal(SKColors.Blue, await Sample(blue));
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Fact]
    public void AChangedShaderCannotBorrowTheTrustOfAnInstalledPreset()
    {
        var preset = TransitionPresets.All.First();
        var document = ProjectDocument.CreateDefault("Trust") with { Graphs = [preset] };
        Assert.Empty(ScriptSources.Enumerate(document));
        var nodes = preset.Graph.Nodes.Select(node => node.Kind == "Shader"
            ? node with { Source = node.Source + "\n// edited" } : node).ToArray();
        Assert.NotEmpty(ScriptSources.Enumerate(document with
        {
            Graphs = [preset with { Graph = preset.Graph with { Nodes = nodes } }]
        }));
    }
}
