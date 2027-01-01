using System.Text.Json;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class ProjectFolderCopyTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-folder-copy-");

    [Fact]
    public void OnlyTypedReferencesChangeWhenAuthoredTextMatchesAGuid()
    {
        var font = Guid.NewGuid();
        var style = Guid.NewGuid();
        var label = font.ToString();
        var caption = new Clip(Guid.NewGuid(), label, ClipKind.Text, 0, 3)
        {
            Text = new(label) { StyleId = style, FontAssetId = font }
        };
        var graph = new GraphAsset(Guid.NewGuid(), "FX",
            new([new(Guid.NewGuid(), "Text", label, 0, 0) { Settings = new() { ["text"] = label } }], []));
        var resource = new ProjectResource(style, "Assets/Title.nvstyle",
            JsonSerializer.Serialize(new TextStyleAsset(style, new() { Family = label, FontAssetId = font })));
        var timeline = new TimelineDocument(Guid.NewGuid(), "Act", "Assets/Act.nvtimeline", 320, 180, new(30))
        {
            Sequence = new() { Tracks = [new(Guid.NewGuid(), label, TrackKind.Standard) { Clips = [caption] }] }
        };
        var document = ProjectDocument.CreateDefault("Labels") with
        {
            TimelineId = timeline.Id, Timelines = [timeline], Sequence = timeline.Sequence
        };
        var ids = new[] { timeline.Id, graph.Id, font, style }.ToDictionary(id => id, _ => Guid.NewGuid());
        var copies = new ProjectSelectionCopy(document, ids);
        var copied = copies.Timeline(timeline.Id, "Act 2", "Assets/Act 2.nvtimeline").Sequence;
        var text = Assert.Single(Assert.Single(copied.Tracks).Clips).Text!;
        Assert.Equal(label, text.Content);
        Assert.Equal(ids[font], text.FontAssetId);
        Assert.Equal(ids[style], text.StyleId);
        var node = Assert.Single(copies.Graph(graph, "FX 2", "Assets/FX 2.nvgraph").Graph.Nodes);
        Assert.Equal(label, node.Label);
        Assert.Equal(label, node.Settings["text"]);
        var result = JsonSerializer.Deserialize<TextStyleAsset>(copies.ResourceSource(resource))!;
        Assert.Equal(label, result.Style.Family);
        Assert.Equal(ids[font], result.Style.FontAssetId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CopyOfNightVoyageKeepsTheTwoTitlesOnItsOwnIntroAfterReopening(bool code)
    {
        var file = await NightVoyage.CreateAsync(root.FullName, includeCode: code, token: TestContext.Current.CancellationToken);
        var project = file.Document;
        var folder = Assert.Single(project.Folders);
        var next = CopyAndReopen(file, folder.Id);
        var copies = next.Timelines.ExceptBy(project.Timelines.Select(t => t.Id), t => t.Id).ToArray();
        Assert.Equal(4, copies.Length);
        if (code)
        {
            var build = ProjectScripts.Compile(next.Scripts, TestContext.Current.CancellationToken);
            Assert.True(build.Success, build.Message);
            Assert.Equal(2, build.Components.Count);
            Assert.Equal(2, build.EditorTools.Count);
        }
        var shared = copies.Single(t => t.Name == "共享片头");
        Assert.Equal(4, next.Subclips.Length);
        foreach (var name in new[] { "夜航", "雨停以前", "夜航 · 竖屏" })
        {
            var timeline = copies.Single(t => t.Name == name);
            var scene = TimelineFiles.Select(next, timeline.Id);
            var instance = Instance(scene);
            Assert.Equal(shared.Id, instance.CompositionId);
            var original = TimelineFiles.Select(project, project.Timelines.Single(t => t.Name == name).Id);
            Assert.NotEqual(Instance(original).Id, instance.Id);
            Assert.Equal(Title(original), Title(scene));
            Assert.NotEqual(AudioAsset(original), AudioAsset(scene));
            Assert.Contains(scene.Subclips, s => s.Selection.AssetId == AudioAsset(scene));
            Assert.DoesNotContain(ProjectReferences.Media(scene.Sequence), id => project.Assets.Any(a => a.Id == id));
            if (code)
            {
                var component = Assert.Single(ProjectReferences.Components(scene.Sequence));
                Assert.DoesNotContain(project.Scripts, s => s.Id == component.ScriptId);
                Assert.Contains(next.Scripts, s => s.Id == component.ScriptId);
            }
        }
        Assert.Equal("雨停以前", Title(TimelineFiles.Select(next, project.Timelines.Single(t => t.Name == "雨停以前").Id)));
    }

    [Fact]
    public async Task CopyOfOneSceneRetainsExternalIntroAndOnlyRemapsTheSelectedAudioAndBeats()
    {
        var file = await NightVoyage.CreateAsync(root.FullName, token: TestContext.Current.CancellationToken);
        var original = file.Document;
        var asset = AudioAsset(original);
        var input = original.Sequence.Tracks.Single(t => t.Clips.Any(c => c.AssetId == asset));
        var controller = Assert.Single(original.Sequence.Controllers) with
        {
            AssetId = null, TrackId = input.Id, Beats = null, AssetBeats = new() { [asset] = new(115, [.05, .57]) }
        };
        var sequence = original.Sequence with { Controllers = [controller] };
        file = ProjectStore.Persist(file with { Document = original with { Sequence = sequence } });
        var next = CopyAndReopen(file, original.TimelineId, asset);
        var copy = TimelineFiles.Select(next, next.Timelines.Single(t => original.Timelines.All(o => o.Id != t.Id)).Id);
        Assert.Equal(Instance(original).CompositionId, Instance(copy).CompositionId);
        Assert.Equal(Title(original), Title(copy));
        var copiedAsset = AudioAsset(copy);
        Assert.NotEqual(asset, copiedAsset);
        var after = Assert.Single(copy.Sequence.Controllers);
        Assert.Equal(copiedAsset, Assert.Single(after.AssetBeats).Key);
        Assert.Equal(.57, after.BeatsFor(copiedAsset)!.Points[1].TotalSeconds);
        Assert.Equal(asset, Assert.Single(Assert.Single(next.Sequence.Controllers).AssetBeats).Key);
    }

    [Fact]
    public void CopiedDrawScriptOnlyFollowsDuplicatedResourcesAndRetainsTheOriginalOnDisk()
    {
        var project = ProjectDocument.CreateDefault("Titles");
        var style = Guid.NewGuid();
        var shared = Guid.NewGuid();
        var script = new ScriptAsset(Guid.NewGuid(), "Draw", "Cards", $$"""
            // @resource {{shared}}
            // Example: {{style}}
            return new DrawCommand(0, 0, 1, 1, 1) { TextStyleId = Guid.Parse("{{style}}") };
            """, []);
        ProjectResource Font(Guid id, string name) => new(id, $"Assets/{name}.nvstyle",
            JsonSerializer.Serialize(new TextStyleAsset(id, new())));
        var file = ProjectCreationService.Create(root.FullName, ScriptAssets.Add(project with
        {
            Resources = [Font(style, "Main"), Font(shared, "Small")]
        }, script, AssetFolders.Root));
        var original = file.Document.Scripts.Single();
        var path = AssetDisk.Resolve(file.DirectoryPath, original.Path!);
        var source = File.ReadAllBytes(path);
        var next = CopyAndReopen(file, script.Id, style);
        var copy = next.Scripts.Single(s => s.Id != original.Id);
        var heading = next.Resources.Single(r => r.Id != shared && r.Id != style);
        var copiedSource = File.ReadAllText(AssetDisk.Resolve(file.DirectoryPath, copy.Path!));
        Assert.Contains($"Guid.Parse(\"{heading.Id}\")", copiedSource);
        Assert.Contains($"// Example: {style}", copiedSource);
        Assert.Contains($"// @resource {shared}", copiedSource);
        var build = ProjectScripts.Compile(next.Scripts, TestContext.Current.CancellationToken);
        Assert.True(build.Success, build.Message);
        var inputs = ResourceReferences.DrawDependencies(next, copy.Id);
        Assert.Contains(heading.Id, inputs);
        Assert.Contains(shared, inputs);
        Assert.DoesNotContain(style, inputs);
        Assert.Equal(source, File.ReadAllBytes(path));
    }

    private static ProjectDocument CopyAndReopen(ProjectFile file, params Guid[] selection)
    {
        var model = new AssetTreeViewModel();
        model.SetContext(file.Document, file);
        using var transfer = new AssetTransfer(file);
        var next = transfer.Copy(selection.Select(id => model.Find(id)!).ToArray(), AssetFolders.Root,
            TestContext.Current.CancellationToken);
        ProjectStore.Persist(file with { Document = next });
        transfer.Accept();
        return ProjectStore.Open(file.Path).Document;
    }

    private static Guid AudioAsset(ProjectDocument document) =>
        document.Sequence.Tracks.SelectMany(t => t.Clips).Single(c => c.Kind == ClipKind.Audio).AssetId!.Value;

    private static Clip Instance(ProjectDocument document) =>
        document.Sequence.Tracks.SelectMany(t => t.Clips).Single(c => c.Kind == ClipKind.Composition);

    private static string Title(ProjectDocument document) =>
        CompositionGraph.Resolve(document, Instance(document)).Sequence.Tracks.Single(t => t.Name == "主标题")
            .Clips.Single().Text!.Content;

    public void Dispose() => root.Delete(true);
}
