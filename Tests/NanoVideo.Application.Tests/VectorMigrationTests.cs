using System.Text.Json;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Tests;

public sealed class VectorMigrationTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nanovideo-vectors-");

    [Fact]
    public void V2SidecarsOpenReadOnlySaveAsAndRecoverFromOriginalVersion()
    {
        var path = WriteLegacy();
        var originals = Files();
        var project = ProjectStore.Open(path);
        Check(project.Document);
        var child = ProjectStore.Open(Path.Combine(root.FullName, "Assets/Timelines/图像.nvtimeline"));
        Assert.Equal("图像", child.Document.TimelineName);
        Assert.Equal(new Vector2(.25, .75), child.Document.Sequence.Tracks[1].Clips[0].Focus);
        Check(AssetDisk.Refresh(project).Document);
        Assert.Equal(originals, Files());

        var copy = ProjectCreationService.Create(root.FullName, project.Document with { Name = "另存" }, project);
        Check(ProjectStore.Open(copy.Path).Document);
        Assert.Equal(originals, Files());

        var saved = ProjectStore.Persist(project with { Document = project.Document with { Name = "新版本" } });
        var backup = Assert.Single(Directory.GetDirectories(Path.Combine(root.FullName, "backup"), "v2-*"));
        var oldPath = Path.Combine(backup, Path.GetFileName(path));
        foreach (var (relative, text) in originals)
        {
            Assert.Equal(text, File.ReadAllText(Path.Combine(backup, relative)));
        }
        Check(ProjectStore.Open(oldPath).Document);
        var restored = ProjectStore.Restore(saved, oldPath);
        Assert.Equal("旧版本", restored.Document.Name);
        Check(restored.Document);
        Assert.Equal(ProjectDocument.CURRENT_VERSION, JsonDocument.Parse(File.ReadAllText(path)).RootElement.GetProperty("FormatVersion").GetInt32());
        var sidecar = File.ReadAllText(Path.Combine(root.FullName, "Assets/Timelines/图像.nvtimeline"));
        Assert.Contains("\"Position\":", sidecar);
        Assert.Contains("\"Vector\":", sidecar);
        Assert.DoesNotContain("\"ScaleX\"", sidecar);
        Assert.DoesNotContain("\"MaskOffsetX\"", sidecar);
        Check(ProjectStore.Open(path).Document);
        var snapshot = ProjectStore.Backup(saved, 1);
        Check(ProjectStore.Restore(saved, snapshot).Document);
        ProjectStore.Save(saved);
        Assert.Single(Directory.GetDirectories(Path.Combine(root.FullName, "backup"), "v2-*"));
    }

    [Fact]
    public void BrokenSecondGraphWriteRestoresEveryPreviouslyReplacedFile()
    {
        var path = WriteLegacy();
        var originals = Files();
        var file = ProjectStore.Open(path);
        var bad = file.Document.Graphs[1];
        var graph = bad.Graph with { Nodes = [bad.Graph.Nodes[0] with { Gain = double.NaN }] };
        var created = new GraphAsset(Guid.NewGuid(), "临时图", new([], []));
        var invalid = file.Document with { Graphs = [file.Document.Graphs[0], created, bad with { Graph = graph }] };
        Assert.Throws<ArgumentException>(() => ProjectStore.Save(file with { Document = invalid }));
        Assert.Equal(originals, Files());
        Assert.False(File.Exists(Path.Combine(root.FullName, "Assets/Graphs/临时图.nvgraph")));
        Assert.Empty(root.GetFiles("*.tmp", SearchOption.AllDirectories));
        Check(ProjectStore.Open(path).Document);
    }

    [Theory]
    [InlineData("样例.nvproj")]
    [InlineData("Assets/Timelines/图像.nvtimeline")]
    [InlineData("Assets/Graphs/变换.nvgraph")]
    public void ChangedExternalFilePreventsUpgradeAndLeavesChangesIntact(string relative)
    {
        var path = WriteLegacy();
        var file = ProjectStore.Open(path);
        File.AppendAllText(Path.Combine(root.FullName, relative), "\n ");
        var before = Files();
        Assert.Throws<IOException>(() => ProjectStore.Save(file));
        Assert.Equal(before, Files());
    }

    [Fact]
    public void LegacyEmbeddedTemplateAndStandaloneNodeGroupUseTheSameMigration()
    {
        var path = WriteLegacy();
        var project = ProjectStore.Open(path);
        var template = Path.Combine(root.FullName, "Templates/Builtin/Builtin.NodeBackdropInk.nvproj");
        var group = Path.Combine(root.FullName, "NodeGroups/Builtin/位置.json");
        var timeline = JsonDocument.Parse(File.ReadAllText(Path.Combine(root.FullName, "Assets/Timelines/图像.nvtimeline"))).RootElement;
        var graph = JsonDocument.Parse(File.ReadAllText(Path.Combine(root.FullName, "Assets/Graphs/变换.nvgraph"))).RootElement;
        JsonFile.Write(template, new
        {
            FormatVersion = 2, Name = "NodeBackdropInk", Width = 640, Height = 360, FrameRate = new FrameRate(60),
            TimelineId = timeline.GetProperty("Id"), Timelines = new[] { timeline }, Graphs = new[] { graph }
        });
        JsonFile.Write(group, graph.GetProperty("Graph"));
        var original = File.ReadAllText(template);
        var catalog = new LibraryCatalog(root.FullName, root.FullName);
        var loaded = catalog.OpenTemplate(Assert.Single(catalog.ListTemplates())).Document;
        Assert.Equal(ProjectDocument.CURRENT_VERSION, loaded.FormatVersion);
        Assert.Equal(new Vector2(12, 28), loaded.Sequence.Tracks[1].Clips[0].Transform.Position);
        Assert.Equal(new Vector2(12, 28), ProjectStore.Restore(project, template).Document.Sequence.Tracks[1].Clips[0].Transform.Position);
        var separate = JsonFile.Read<NodeGraph>(group);
        var transform = separate.Nodes.Single(n => n.Kind == "Transform");
        Assert.Contains(transform.Ports, p => p.Id == "position" && p.Type == "Vector2");
        Assert.Equal("x", separate.Connections[0].Input);
        Assert.Equal(original, File.ReadAllText(template));
    }

    private static void Check(ProjectDocument document)
    {
        Assert.Equal(ProjectDocument.CURRENT_VERSION, document.FormatVersion);
        var parent = document.Sequence.Tracks[0].Clips[0];
        var child = CompositionGraph.Resolve(document, parent);
        var group = child.Sequence.Tracks[0];
        Assert.Equal(new Vector2(2, 3), group.Transform.Scale);
        Assert.Equal(new Vector2(2, 6), group.Curves.Single().EvaluateVector(1));
        var clip = child.Sequence.Tracks[1].Clips[0];
        Assert.Equal(new Vector2(12, 28), clip.Transform.Position);
        Assert.Equal(new Vector2(.125, .5), clip.Transform.Anchor);
        Assert.Equal(new Vector2(.25, .75), clip.Focus);
        Assert.Equal(new Vector2(3, 4), clip.Mask!.Offset);
        Assert.Equal(new Vector2(7, 4), LayerChannels.At(clip, 1).Mask!.Offset);
        var curve = clip.Curves.Single(c => c.Property == "Position");
        Assert.Equal([-1d, 0, 1, 2], curve.Keys.Select(k => k.Time));
        Assert.Equal(new Vector2(15.625, 20), curve.EvaluateVector(.5));
        Assert.Equal(new Vector2(50, 40), curve.EvaluateVector(1));
        Assert.Equal(2, clip.Effects.Length);
        Assert.Equal(clip.Effects[0].GraphId, clip.Effects[1].GraphId);
        Assert.Equal(11, clip.Effects[0].Parameters.Single().Value);
        Assert.Equal(21, clip.Effects[1].Parameters.Single().Value);
        var graph = document.Graphs.Single(g => g.Kind == GraphKind.Subgraph).Graph;
        var transform = graph.Nodes.Single(n => n.Kind == "Transform");
        Assert.Contains(transform.Ports, p => p.Id == "position" && p.Type == "Vector2");
        Assert.Equal("x", graph.Connections[0].Input);
        Assert.Equal("7", transform.Settings["y"]);
        Assert.All(clip.Effects, instance => Assert.Equal(instance.Parameters.Single().Key, instance.Curves[0].Property));
    }

    private Dictionary<string, string> Files() => Directory.EnumerateFiles(Path.Combine(root.FullName, "Assets"), "*",
        SearchOption.AllDirectories).Concat(Directory.EnumerateFiles(root.FullName, "*.nvproj"))
        .ToDictionary(path => Path.GetRelativePath(root.FullName, path), File.ReadAllText);

    // 旧工程输入保持独立，避免由当前模型反向序列化得到伪 v2 测试数据。
    private string WriteLegacy()
    {
        var path = Path.Combine(root.FullName, "样例.nvproj");
        var first = new { Id = Guid.NewGuid(), Path = "Assets/Timelines/主线.nvtimeline" };
        var second = new { Id = Guid.NewGuid(), Path = "Assets/Timelines/图像.nvtimeline" };
        var graph = new { Id = Guid.NewGuid(), Path = "Assets/Graphs/变换.nvgraph" };
        var effect = new { Id = Guid.NewGuid(), Path = "Assets/Effects/滤镜.nvgraph" };
        var input = Guid.NewGuid();
        var transform = Guid.NewGuid();
        var group = Guid.NewGuid();
        var format = new { Numerator = 60, Denominator = 1 };
        var property = input.ToString("N");
        JsonFile.Write(path, new
        {
            FormatVersion = 2, Name = "旧版本", ScriptNamespace = "Demo", TimelineId = first.Id,
            TimelineFiles = new[] { first, second }, GraphFiles = new[] { graph, effect },
            Assets = Array.Empty<object>(), Scripts = Array.Empty<object>(), Folders = Array.Empty<object>(),
            AssetFolderIds = new { }, ScriptFolderIds = new { }
        });
        var nested = new { Id = Guid.NewGuid(), Name = "嵌套", Kind = "Composition", Start = 0, Duration = 4, CompositionId = second.Id };
        var parent = new { Id = Guid.NewGuid(), Name = "主线", Kind = "Standard", Clips = new[] { nested } };
        JsonFile.Write(Path.Combine(root.FullName, first.Path), new
        {
            first.Id, first.Path, Name = "主线", Width = 640, Height = 360, FrameRate = format,
            Sequence = new { Tracks = new[] { parent } }
        });
        static object Key(double time, double value, string interpolation = "Linear") =>
            new { Time = time, Value = value, Interpolation = interpolation };
        static object Curve(string property, params object[] keys) => new { Property = property, Keys = keys };
        object Instance(double value) => new
        {
            Id = Guid.NewGuid(), GraphId = effect.Id, Parameters = new Dictionary<string, double> { [property] = value },
            Curves = new[] { Curve(property, Key(0, value), Key(2, value + 2)) }
        };
        var picture = new
        {
            Id = Guid.NewGuid(), Name = "图片", Kind = "Image", Duration = 4, FocusX = .25, FocusY = .75,
            Transform = new { X = 12, Y = 28, AnchorX = .125 }, Mask = new { OffsetX = 3, OffsetY = 4 },
            Curves = new[]
            {
                Curve("X", Key(0, 0, "Smooth"), Key(2, 100)),
                Curve("Y", Key(-1, 20, "Step"), Key(1, 40)), Curve("MaskOffsetX", Key(0, 7))
            },
            Effects = new[] { Instance(11), Instance(21) }
        };
        var rows = new object[]
        {
            new
            {
                Id = group, Name = "组", Kind = "Group", Transform = new { ScaleX = 2, ScaleY = 3 },
                Curves = new[] { Curve("ScaleY", Key(0, 4), Key(2, 8)) }
            },
            new { Id = Guid.NewGuid(), Name = "图像", Kind = "Standard", ParentId = group, Clips = new[] { picture } }
        };
        JsonFile.Write(Path.Combine(root.FullName, second.Path), new
        {
            second.Id, second.Path, Name = "图像", Width = 640, Height = 360, FrameRate = format, Sequence = new { Tracks = rows }
        });
        var number = new { Id = "value", Name = "SequenceValue", Type = "Number", IsOutput = true };
        var nodes = new object[]
        {
            new { Id = input, Kind = "GraphInput", Label = "SequenceX", Ports = new[] { number } },
            new
            {
                Id = transform, Kind = "Transform", Label = "LibraryLakeMirror", Settings = new { y = "7" },
                Ports = new[] { number with { Id = "x", IsOutput = false }, number with { Id = "y", IsOutput = false } }
            }
        };
        var connections = new[] { new { From = input, Output = "value", To = transform, Input = "x" } };
        JsonFile.Write(Path.Combine(root.FullName, graph.Path), new
        {
            graph.Id, graph.Path, Name = "变换", Kind = "Subgraph", Graph = new { Nodes = nodes, Connections = connections }
        });
        var reference = new { Id = Guid.NewGuid(), Kind = "Subgraph", Label = "引用", GraphId = graph.Id };
        JsonFile.Write(Path.Combine(root.FullName, effect.Path), new
        {
            effect.Id, effect.Path, Name = "滤镜", Kind = "Filter", Graph = new { Nodes = new object[] { reference }, Connections = Array.Empty<object>() }
        });
        return path;
    }

    public void Dispose() => root.Delete(true);
}
