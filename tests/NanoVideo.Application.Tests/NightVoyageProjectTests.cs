using System.Text.Json;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Tests;

public sealed class NightVoyageProjectTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-voyage-");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FourRealTimelinesShareAnUnrestrictedFolderAndLocalMedia(bool includeCode)
    {
        var project = await NightVoyage.CreateAsync(root.FullName, "练习册", includeCode);
        var document = project.Document;
        Assert.Equal("练习册", document.Name);
        Assert.Equal(NightVoyage.Name, document.TimelineName);
        Assert.Equal((NightVoyage.WIDTH, NightVoyage.HEIGHT), (document.Width, document.Height));
        Assert.Equal(NightVoyage.FrameRate, document.FrameRate);
        Assert.Equal(4, document.Timelines.Length);
        var sounds = document.Timelines.SelectMany(t => t.Sequence.Tracks.SelectMany(track => track.Clips)
            .Where(c => c.Kind == ClipKind.Audio).Select(c => (Timeline: t, Clip: c))).ToDictionary(s => s.Timeline.Id, s => s.Clip);
        Assert.Equal(3, sounds.Count);
        Assert.NotEqual(sounds[document.TimelineId].AssetId, sounds[document.Timelines.Single(t => t.Name == "雨停以前").Id].AssetId);
        var folder = Assert.Single(document.Folders);
        Assert.Equal("潮汐来信", folder.Name);
        var paths = document.Timelines.Select(t => t.Path).Concat(document.Graphs.Select(g => g.Path))
            .Concat(document.Assets.Select(a => a.Path)).Concat(document.Resources.Select(r => r.Path))
            .Concat(document.Scripts.Select(s => s.Path!)).ToArray();
        Assert.All(paths, path =>
        {
            Assert.Equal("Assets/潮汐来信", Path.GetDirectoryName(path)?.Replace('\\', '/'));
            Assert.True(File.Exists(Path.Combine(project.DirectoryPath, path)), path);
        });
        Assert.All(document.Assets, asset =>
        {
            Assert.StartsWith("Assets/", asset.Path);
            Assert.Equal(folder.Id, AssetFolders.FolderOf(document, asset));
        });
        foreach (var font in DefaultFonts.Resources)
        {
            Assert.Contains(document.Resources, asset => asset.Id == font.Id && asset.IsFont && !asset.Missing);
        }
        Assert.Contains("Assets/潮汐来信/主标题.nvstyle", paths);
        Assert.Contains("Assets/潮汐来信/星轨.nvgraph", paths);
        Assert.Equal(2, document.Subclips.Length);
        Assert.All(document.Subclips, subclip =>
        {
            var asset = document.Assets.Single(a => a.Id == subclip.Selection.AssetId);
            Assert.True(subclip.Selection.Accepts(asset, 24));
            Assert.Equal(SourceStreams.AudioOnly, subclip.Selection.Streams);
        });
        foreach (var timeline in document.Timelines)
        {
            var reopened = ProjectStore.Open(Path.Combine(project.DirectoryPath, timeline.Path));
            Assert.Equal(timeline.Id, reopened.Document.TimelineId);
            if (sounds.ContainsKey(timeline.Id))
            {
                Assert.Equal(12, reopened.Document.Sequence.Markers.Count(m => m.Kind == MarkerKind.Chapter));
                Assert.All(reopened.Document.Sequence.Tracks, track =>
                {
                    Assert.Null(track.RenderQueue);
                    Assert.All(track.Clips, clip => Assert.Null(clip.RenderQueue));
                });
            }
        }
        var portrait = Assert.Single(document.Timelines, t => t.Variant is not null);
        Assert.Equal(document.TimelineId, portrait.Variant!.SourceId);
        Assert.Equal((1080, 1920), (portrait.Width, portrait.Height));
        Assert.Equal(document.Sequence.Tracks.Length + 1, portrait.Sequence.Tracks.Length);
        var branch = project with { Document = TimelineFiles.Select(document, portrait.Id) };
        var versions = new ProjectVersions(branch);
        Assert.Equal(document.TimelineId, (await versions.VerifyAsync(portrait.Variant.BaseVersion)).TimelineId);
        Assert.Equal(portrait.Id, (await versions.VerifyAsync(versions.ValidVersion()!)).TimelineId);
        var automatic = await CompositionVariants.RefreshAsync(project);
        Assert.Empty(automatic.Failures);
        Assert.Empty(automatic.Conflicts);
        Assert.Empty(automatic.Updated);
        if (includeCode)
        {
            Assert.Equal(3, document.Scripts.Length);
            foreach (var name in new[] { "Pulse.cs", "Chapters.cs", "星光.hlsl", "星光.nvmat" })
            {
                Assert.Contains("Assets/潮汐来信/" + name, paths);
            }
            var pulse = document.Scripts.Single(script => script.Label == "Pulse");
            var instance = Assert.Single(ProjectReferences.Components(document.Sequence));
            Assert.Equal(pulse.Id, instance.ScriptId);
            var material = JsonSerializer.Deserialize<MaterialAsset>(document.Resources.Single(r => r.Extension == ".nvmat").Source)!;
            Assert.Equal(document.Scripts.Single(s => s.Kind == "Shader").Id, material.ShaderId);
            Assert.Contains(ProjectReferences.Effects(document.Sequence), effect => effect.Material?.MaterialId == material.Id);
        }
        else
        {
            Assert.Empty(document.Scripts);
            Assert.Empty(ProjectReferences.Components(document.Sequence));
            Assert.DoesNotContain(document.Resources, item => item.Extension == ".nvmat");
        }
        if (Environment.GetEnvironmentVariable("NANOVIDEO_VOYAGE_PROJECTS") is { Length: > 0 } destination)
        {
            await NightVoyage.CreateAsync(destination, includeCode ? "夜航 · 可编程" : "夜航", includeCode);
        }
    }

    [Fact]
    public async Task OrdinaryEditionCanChangeTitlesSelectionsAndEffectsWithoutEditingTheSharedSource()
    {
        var project = await NightVoyage.CreateAsync(root.FullName);
        var document = project.Document;
        var first = Instance(document);
        var second = Instance(TimelineFiles.Select(document, document.Timelines.Single(t => t.Name == "雨停以前").Id));
        Assert.Equal(first.CompositionId, second.CompositionId);
        Assert.Equal("夜航", Title(document, first));
        Assert.Equal("雨停以前", Title(document, second));
        var title = document.Timelines.Single(t => t.Id == first.CompositionId).Sequence.Parameters[0];
        var input = document.Graphs.Single().Graph.Nodes.Single(n => n.Kind == "GraphInput" && n.Ports[0].Type == "Number");
        var key = input.Id.ToString("N");
        Clip Change(Clip clip)
        {
            if (clip.Id == first.Id)
            {
                return clip with { PropertyOverrides = [new(title.Address) { Text = "灯塔" }] };
            }
            return clip with
            {
                Effects = clip.Effects.Select(e => e with { Parameters = new() { [key] = .25 } }).ToArray()
            };
        }
        var selection = document.Subclips[0];
        var renamed = ProjectSubclips.Rename(document, selection.Id, "潮汐");
        var edited = renamed with
        {
            Sequence = renamed.Sequence with
            {
                Tracks = renamed.Sequence.Tracks.Select(t => t with { Clips = t.Clips.Select(Change).ToArray() }).ToArray()
            }
        };
        ProjectStore.Persist(project with { Document = edited });
        var reopened = ProjectStore.Open(project.Path).Document;
        Assert.Equal("灯塔", Title(reopened, Instance(reopened)));
        Assert.Equal("夜航", Title(reopened, first));
        Assert.Equal("雨停以前", Title(reopened, second));
        Assert.Equal(.25, Assert.Single(ProjectReferences.Effects(reopened.Sequence)).Parameters[key]);
        Assert.Equal("潮汐", reopened.Subclips.Single(s => s.Id == selection.Id).Name);
        Assert.Empty(reopened.Scripts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProjectCopyStillInheritsFromItsOwnSourceAfterMovingTheOriginalAway(bool throughLibrary)
    {
        var source = await NightVoyage.CreateAsync(root.FullName, includeCode: true);
        var library = new LibraryCatalog(root.FullName);
        var copy = throughLibrary
            ? library.CreateProject(library.SaveTemplate("灯塔", source), root.FullName, "巡演版")
            : ProjectCreationService.Create(root.FullName, source.Document with { Name = "巡演版" }, source);
        Directory.Move(source.DirectoryPath, Path.Combine(root.FullName, "archived"));
        var reopened = ProjectStore.Open(copy.Path);
        var branch = reopened.Document.Timelines.Single(t => t.Variant is not null);
        var versions = new ProjectVersions(reopened);
        await versions.VerifyAsync(branch.Variant!.BaseVersion);
        var current = reopened.Document.Sequence;
        var changed = current with
        {
            Markers = current.Markers.Select((marker, i) => i == 0 ? marker with { Name = "启航" } : marker).ToArray()
        };
        var result = await CompositionVariants.RefreshAsync(reopened with
        {
            Document = reopened.Document with { Sequence = changed }
        });
        Assert.Empty(result.Failures);
        Assert.Empty(result.Conflicts);
        Assert.Equal(branch.Id, Assert.Single(result.Updated));
        var updated = result.Document.Timelines.Single(t => t.Id == branch.Id);
        Assert.Equal("启航", updated.Sequence.Markers[0].Name);
        Assert.Equal(1080, updated.Width);
        Assert.Equal(branch.Sequence.Tracks.Length, updated.Sequence.Tracks.Length);
    }

    [Fact]
    public async Task CancellationAndNameCollisionCannotLeaveAPartialOrReplaceAnExistingProject()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            NightVoyage.CreateAsync(root.FullName, token: cancelled.Token));
        Assert.Empty(root.GetFileSystemInfos());
        var existing = root.CreateSubdirectory("夜航");
        var note = Path.Combine(existing.FullName, "保留.txt");
        File.WriteAllText(note, "original");
        await Assert.ThrowsAsync<IOException>(() => NightVoyage.CreateAsync(root.FullName));
        Assert.Equal("original", File.ReadAllText(note));
        Assert.Single(existing.GetFiles());
        Assert.Empty(root.GetDirectories(".nvproj-*"));
    }

    private static Clip Instance(ProjectDocument document) =>
        document.Sequence.Tracks.SelectMany(t => t.Clips).Single(c => c.Kind == ClipKind.Composition);

    private static string Title(ProjectDocument document, Clip instance) =>
        CompositionGraph.Resolve(document, instance).Sequence.Tracks.Single(t => t.Name == "主标题").Clips.Single().Text!.Content;

    public void Dispose() => root.Delete(true);
}
