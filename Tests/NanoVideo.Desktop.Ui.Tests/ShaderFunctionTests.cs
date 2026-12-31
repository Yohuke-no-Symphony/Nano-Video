using Avalonia.Headless.XUnit;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Playback;
using NanoVideo.Desktop.ScriptProjects;
using NanoVideo.Desktop.Studio;
using NanoVideo.Graph;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class ShaderFunctionTests
{
    [Fact]
    public async Task InlineFunctionRecoveryRestoresOnlyCodeAndKeepsInstanceEdits()
    {
        var token = TestContext.Current.CancellationToken;
        var document = Document();
        var script = document.Scripts.Single();
        var original = document.Graphs.Single();
        GraphAsset Inline(string source) => original with
        {
            Graph = original.Graph with
            {
                Nodes = original.Graph.Nodes.Select(node => node.Kind == "ShaderFunction"
                    ? node with { ScriptId = null, Source = source } : node).ToArray()
            }
        };
        var directory = Directory.CreateTempSubdirectory("nv-inline-function-");
        try
        {
            var doc = document with { Scripts = [], Graphs = [Inline(script.Source)] };
            Assert.True(ScriptVersion.RequiresCompilation(doc));
            var file = ProjectCreationService.Create(directory.FullName, doc);
            var good = ScriptVersion.Compile([], token, graphs: doc.Graphs);
            Assert.True(good.Success);
            LastScriptBuild.Save(directory.FullName, file, good);
            var changed = Inline(script.Source.Replace("0.5", "BadSymbol")) with { Name = "Edited" };
            var broken = file.Document with { Graphs = [changed] };
            var failed = ScriptVersion.Compile([], token, graphs: broken.Graphs);
            Assert.True(failed.Blocks(broken));
            var cached = Assert.IsType<ScriptVersion>(LastScriptBuild.Load(directory.FullName, file with { Document = broken }));
            var restored = ScriptVersion.RestoreFunctions(broken.Graphs, cached.InlineFunctions());
            Assert.Equal("Edited", restored.Single().Name);
            Assert.Contains("BadSymbol", changed.Graph.Nodes.Single(n => n.Kind == "ShaderFunction").Source);
            Assert.InRange(await Red(file with { Document = broken with { Graphs = restored } }), 126, 129);
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Fact]
    public void FunctionChecksCompileGeneratedProgramsAndTraceHeaderLocationsAndMaterialDependencies()
    {
        var token = TestContext.Current.CancellationToken;
        var document = Document();
        var script = document.Scripts.Single();
        var graph = document.Graphs.Single();
        var good = ScriptVersion.Compile([script], token, graphs: document.Graphs);
        Assert.True(good.Success);
        var broken = script with { Source = script.Source.Replace("0.5", "MissingGain") };
        var bad = ScriptVersion.Compile([broken], token, graphs: document.Graphs);
        var error = Assert.Single(bad.Errors, item => item.IsError);
        Assert.Equal((script.Id, script.Path, 3), (error.ScriptId, error.FilePath, error.Line));
        Assert.Contains("MissingGain", error.Message);
        Assert.True(bad.Blocks(document));
        Assert.False(bad.Blocks(document with { Sequence = new() }));
        var header = new ProjectResource(Guid.NewGuid(), "Assets/Shared.hlsli", """
            float Gain()
            {
                return MissingInclude;
            }
            """);
        var library = script with { Source = "#include \"Shared.hlsli\"\n" + script.Source.Replace("0.5", "Gain()") };
        var material = new MaterialAsset(Guid.NewGuid(), graph.Id);
        var resource = new ProjectResource(material.Id, "Assets/Test.nvmat", System.Text.Json.JsonSerializer.Serialize(material));
        var layer = document.Sequence.Tracks.Single().Clips.Single() with
        {
            Effects = [new(Guid.NewGuid(), Guid.Empty) { Role = EffectRole.ContentMaterial, Material = new(material.Id) }]
        };
        var linked = document with
        {
            Sequence = new() { Tracks = [document.Sequence.Tracks[0] with { Clips = [layer] }] },
            Resources = [header, resource], Scripts = [library]
        };
        var failed = ScriptVersion.Compile([library], token, resources: linked.Resources, graphs: linked.Graphs);
        var diagnostic = Assert.Single(failed.Errors, item => item.IsError);
        Assert.Equal((header.Id, header.Path, 3), (diagnostic.ScriptId, diagnostic.FilePath, diagnostic.Line));
        Assert.True(failed.Blocks(linked));
        var fixedHeader = header with { Source = header.Source.Replace("MissingInclude", "0.5") };
        Assert.True(ScriptVersion.Compile([library], token, resources: [fixedHeader, resource], graphs: linked.Graphs).Success);
        var changed = graph with
        {
            Graph = graph.Graph with
            {
                Nodes = graph.Graph.Nodes.Select(node => node.Kind == "ShaderFunction"
                    ? node with { Settings = new() { ["Function"] = "Renamed" } } : node).ToArray()
            }
        };
        Assert.False(good.Matches([script], graphs: [changed]));
        var invalid = ScriptVersion.Compile([script], token, graphs: [changed]);
        Assert.False(invalid.Success);
        Assert.Equal(script.Id, invalid.Errors.Single().ScriptId);
    }

    [AvaloniaFact]
    public async Task BrokenFunctionKeepsLastWorkingPreviewUntilRepaired()
    {
        var directory = Directory.CreateTempSubdirectory("nv-function-reload-");
        var host = new StudioHost(directory.FullName);
        host.Configure(host.Settings with { AutoRefreshAssets = false, OpenScriptsExternally = false });
        var window = App.CreateMainWindow();
        var studio = new StudioController(window, host);
        try
        {
            var project = ProjectCreationService.Create(directory.FullName, Document());
            var trust = new ScriptTrust();
            trust.Open(directory.FullName, project.Path);
            trust.Grant(true);
            studio.Attach(project);
            window.Show();
            var script = project.Document.Scripts.Single();
            var path = Path.Combine(project.DirectoryPath, script.Path!);
            File.WriteAllText(path, script.Source.Replace("0.5", "MissingGain"));
            studio.Attach(ProjectStore.Open(project.Path));
            Assert.True(studio.KeepRunningVersion);
            Assert.True(studio.TryPlaybackFile(studio.File!, out var fallback, out _));
            Assert.Equal(script.Source, Assert.Single(fallback.Document.Scripts).Source);
            Assert.InRange(await Red(fallback), 126, 129);
            Assert.Contains("MissingGain", File.ReadAllText(path));
            File.WriteAllText(path, script.Source.Replace("0.5", "0.25"));
            studio.Edit(ProjectStore.Open(project.Path).Document);
            await studio.RefreshDiagnosticsAsync();
            Assert.False(studio.KeepRunningVersion);
            Assert.True(studio.TryPlaybackFile(studio.File!, out var repaired, out _));
            Assert.InRange(await Red(repaired), 62, 65);
        }
        finally
        {
            window.Close();
            directory.Delete(true);
        }
    }

    private static async Task<int> Red(ProjectFile project)
    {
        using var pipeline = await FramePipeline.LoadAsync(project, TestContext.Current.CancellationToken, true);
        var draw = await pipeline.EvaluateAsync(new(0, project.Document.FrameRate), TestContext.Current.CancellationToken);
        using var bitmap = new SKBitmap(32, 32);
        using var canvas = new SKCanvas(bitmap);
        draw(canvas);
        return bitmap.GetPixel(16, 16).Red;
    }

    private static ProjectDocument Document()
    {
        var script = new ScriptAsset(Guid.NewGuid(), "Shader", "Tint", """
            float4 Tint(float4 c)
            {
                return float4(c.rgb * 0.5, c.a);
            }
            """, []) { Path = "Assets/Tint.hlsl" };
        var function = ShaderGraphs.Function(ShaderGraphs.CreateNode("ShaderFunction", 0, 0) with { ScriptId = script.Id },
            script.Source, "Tint");
        var graph = ShaderGraphs.Create("Function");
        var pixel = graph.Graph.Nodes.Single(node => node.Kind == "ShaderPixel");
        var sample = graph.Graph.Nodes.Single(node => node.Kind == "ShaderSample");
        graph = graph with
        {
            Graph = new([.. graph.Graph.Nodes, function],
            [
                .. graph.Graph.Connections.Where(edge => edge.To != pixel.Id),
                new(sample.Id, "value", function.Id, "c"), new(function.Id, "value", pixel.Id, "color")
            ])
        };
        var clip = new Clip(Guid.NewGuid(), "Title", ClipKind.Shape, 0, 1)
        {
            Shape = new() { Fill = 0xFFFF0000 },
            Effects = [ComponentCatalog.Get(EffectRole.ShaderGraph).Create(Guid.NewGuid(), graph.Id)]
        };
        return new("Reload", 32, 32, new(4))
        {
            Graphs = [graph], Scripts = [script],
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [clip] }] }
        };
    }
}
