using System.Text;
using System.Text.Json;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Tests;

public sealed class ProjectVersionsTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nanovideo-versions-");

    [Fact]
    public async Task NestedVersionKeepsReachableArtworkHelpersMaterialsIncludesAndFontsAfterTheOriginalFilesChange()
    {
        var video = Media("movie.mp4", AssetKind.Video, "source");
        var texture = Media("texture.png", AssetKind.Image, "artwork");
        var unrelated = new ProjectAsset(Guid.NewGuid(), AssetKind.Audio, "Assets/Unused/missing.wav", false);
        var font = new ProjectResource(Guid.NewGuid(), "Assets/Mixed/Type.ttf");
        File.WriteAllText(Full(font.Path), "font bytes");
        var styleId = Guid.NewGuid();
        var style = new ProjectResource(styleId, "Assets/Mixed/Heading.nvstyle",
            JsonSerializer.Serialize(new TextStyleAsset(styleId, new() { FontAssetId = font.Id })));
        var shader = new ScriptAsset(Guid.NewGuid(), "Shader", "Glow", "#include \"lib/filter.hlsli\"", [])
            { Path = "Assets/Mixed/Glow.hlsl" };
        var filter = new ProjectResource(Guid.NewGuid(), "Assets/Mixed/lib/filter.hlsli", "#include \"../Params.hlsli\"");
        var parameters = new ProjectResource(Guid.NewGuid(), "Assets/Mixed/Params.hlsli", "static const float gain = 1;");
        var materialId = Guid.NewGuid();
        var material = new ProjectResource(materialId, "Assets/Mixed/Glow.nvmat",
            JsonSerializer.Serialize(new MaterialAsset(materialId, shader.Id) { Textures = new() { ["main"] = texture.Id } }));
        var helper = new ScriptAsset(Guid.NewGuid(), "Code", "Utility", "public static class Utility { }", [])
            { Path = "Assets/Mixed/Utility.cs" };
        File.WriteAllText(Full(helper.Path), helper.Source, new UTF8Encoding(true));
        var component = new ScriptAsset(Guid.NewGuid(), "Code", "Pulse", "public sealed class Pulse { }", [])
            { Path = "Assets/Mixed/Pulse.cs" };
        var nested = new GraphAsset(Guid.NewGuid(), "Nested",
            new([new(Guid.NewGuid(), "LoadMaterial", "Tint", 0, 0) { MaterialId = material.Id }], []))
        {
            Path = "Assets/Mixed/Nested.nvgraph"
        };
        var graph = new GraphAsset(Guid.NewGuid(), "Grade",
            new([new(Guid.NewGuid(), "Subgraph", "Tint", 0, 0) { GraphId = nested.Id }], []))
        {
            Path = "Assets/Mixed/Grade.nvgraph", Kind = GraphKind.Filter
        };
        var layer = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 2, 1)
        {
            Text = new("Before") { StyleId = style.Id },
            Components = [new(Guid.NewGuid(), component.Id)],
            Effects = [new(Guid.NewGuid(), graph.Id)]
        };
        var leaf = Timeline("Leaf", new Clip(Guid.NewGuid(), "Video", ClipKind.Video, 0, 2) { AssetId = video.Id }, layer);
        var scene = Timeline("Scene", Nested(leaf));
        var active = Timeline("Master", Nested(scene));
        var unused = Timeline("Other", new Clip(Guid.NewGuid(), "Skipped", ClipKind.Audio, 0, 2) { AssetId = unrelated.Id });
        var initial = Project(active, video, texture, unrelated);
        var file = initial with
        {
            Document = initial.Document with
            {
                Timelines = [active, unused, scene, leaf], Graphs = [graph, nested],
                Resources = [font, style, material, parameters, filter],
                Scripts = [shader, helper, component]
            }
        };
        var versions = new ProjectVersions(file);
        var saved = await versions.SaveAsync("variant-base");
        Assert.Equal(3, saved.Dependencies.Count(item => item.Kind == "Timeline"));
        Assert.Equal(2, saved.Dependencies.Count(item => item.Kind == "Graph"));
        Assert.Equal(2, saved.Dependencies.Count(item => item.Kind == "Include"));
        Assert.DoesNotContain(saved.Dependencies, item => item.Id == unrelated.Id || item.Id == unused.Id);
        Assert.All(saved.Dependencies, item => Assert.True(item.Stored));
        Assert.Equal(saved.Id, (await versions.SaveAsync("copy")).Id);
        var originalHelper = File.ReadAllBytes(Full(helper.Path));
        Directory.Delete(Full("Assets"), recursive: true);
        leaf.Sequence.Tracks[0].Clips[1] = layer with { Text = new("After") };
        Assert.Equal(saved.Id, (await versions.VerifyAsync(saved.Id)).Id);
        var restored = await versions.ReadAsync(saved.Id);
        Assert.Equal("Before", restored.Timelines.Single(item => item.Id == leaf.Id).Sequence.Tracks[0].Clips[1].Text?.Content);
        Assert.Equal(video.Path, restored.Assets.Single(asset => asset.Id == video.Id).Path);
        using var job = await versions.OpenAsync(saved.Id);
        var queued = job.File;
        Assert.Equal(saved.Id, job.VersionId);
        Assert.True(File.Exists(queued.Path));
        Assert.Equal(3, ProjectStore.Open(queued.Path).Document.Timelines.Length);
        Assert.Equal(originalHelper, File.ReadAllBytes(AssetDisk.Resolve(queued.DirectoryPath, helper.Path)));
        Assert.Equal("font bytes", File.ReadAllText(AssetDisk.Resolve(queued.DirectoryPath, font.Path)));
        Assert.Equal("artwork", File.ReadAllText(AssetDisk.Resolve(queued.DirectoryPath, texture.Path)));
        Assert.Equal("source", File.ReadAllText(AssetDisk.Resolve(queued.DirectoryPath, video.Path)));
        Assert.Contains(parameters.Source, ShaderIncludes.Expand(queued.Document.Resources, shader.Path, shader.Source));
        Assert.Contains(Full(video.Path), job.Inputs);
        Assert.Contains(Full(font.Path), job.Inputs);
        Assert.False(Directory.Exists(Full("Assets")));
    }

    [Fact]
    public async Task ExternalFilesRequireMatchingBytesUnlessThisReferenceRetainedACopy()
    {
        var external = Full("source.mp4");
        File.WriteAllText(external, "original");
        var stamp = File.GetLastWriteTimeUtc(external);
        var linked = new ProjectAsset(Guid.NewGuid(), AssetKind.Video, external, true);
        var file = Project(Timeline("Master", Video(linked)), linked);
        var versions = new ProjectVersions(file);
        var plain = await versions.SaveAsync("external");
        var preserved = await versions.SaveAsync("protected", copyLinked: true);
        Assert.False(plain.Dependencies.Single(item => item.Id == linked.Id).Stored);
        Assert.True(preserved.Dependencies.Single(item => item.Id == linked.Id).Stored);
        using var queued = await versions.OpenAsync(plain.Id);
        File.WriteAllText(external, "replaced");
        File.SetLastWriteTimeUtc(external, stamp);
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => versions.VerifyAsync(plain.Id));
        Assert.Contains(external, error.Message);
        await Assert.ThrowsAsync<InvalidDataException>(() => versions.OpenAsync(plain.Id));
        Assert.Equal(external, Assert.Single((await versions.ReadAsync(plain.Id)).Assets).Path);
        Assert.Equal("original", QueuedText(queued));
        using var old = await versions.OpenAsync(preserved.Id);
        Assert.Equal("original", QueuedText(old));
        Assert.Contains(external, old.Inputs);
        var asset = Assert.Single(old.File.Document.Assets);
        Assert.False(asset.Linked);
        Assert.Equal("source.mp4", asset.Name);
        Assert.StartsWith("Assets/", asset.Path);
        Assert.EndsWith(".mp4", asset.Path);
        using var current = await versions.FreezeAsync();
        Assert.Null(current.VersionId);
        File.Delete(external);
        Assert.Equal("replaced", QueuedText(current));
        Assert.Equal("original", QueuedText(old));
        var path = current.File.DirectoryPath;
        current.Dispose();
        Assert.False(Directory.Exists(path));
        Assert.True(Directory.Exists(old.File.DirectoryPath));
    }

    [Fact]
    public async Task ReferencesRetainSharedObjectsAndExplicitHistoryWhileQueuedCopiesStayIndependent()
    {
        var video = Media("main.mp4", AssetKind.Video, "shared bytes");
        var copy = Media("copy.mp4", AssetKind.Video, "shared bytes");
        var active = Timeline("Master", Video(video), Video(copy) with { Start = 2 });
        var first = Project(active, video, copy);
        var versions = new ProjectVersions(first);
        var a = await versions.SaveAsync("base");
        versions.Retain("undo", a.Id);
        Assert.Single(a.Dependencies.Where(item => item.Kind == "Media").Select(item => item.Hash).Distinct());
        var renamed = new ProjectVersions(first with { Document = first.Document with { TimelineName = "Renamed" } });
        var b = await renamed.SaveAsync("base");
        Assert.NotEqual(a.Id, b.Id);
        Assert.Equal(a.Id, versions.References()["undo"]);
        Assert.Equal(b.Id, versions.References()["base"]);
        Assert.True(versions.Release("base"));
        Assert.False(versions.Release("base"));
        Assert.Equal(new VersionCleanup(0, 0, 0), versions.Collect([b.Id]));
        var retained = await versions.OpenAsync(b.Id);
        using (retained)
        {
            var cleaned = versions.Collect();
            Assert.Equal(1, cleaned.Versions);
            Assert.Equal(1, cleaned.Objects);
            Assert.True(cleaned.Bytes > 0);
            await Assert.ThrowsAsync<InvalidDataException>(() => versions.ReadAsync(b.Id));
            Assert.Equal(a.Id, (await versions.VerifyAsync(a.Id)).Id);
            var unrelated = Full("versions/objects/notes.txt");
            File.WriteAllText(unrelated, "unmanaged");
            versions.Release("undo");
            var removed = versions.Collect();
            Assert.Equal(1, removed.Versions);
            Assert.Equal(2, removed.Objects);
            Assert.Equal("unmanaged", File.ReadAllText(unrelated));
            Assert.Equal("shared bytes", File.ReadAllText(AssetCatalog.Resolve(retained.File, retained.File.Document.Assets[0])));
        }
        Assert.False(Directory.Exists(retained.File.DirectoryPath));
    }

    [Fact]
    public async Task CancellationAndFailurePreserveThePreviousReferenceAndLeaveNoPartialTask()
    {
        var video = Media("movie.mp4", AssetKind.Video, "payload");
        var file = Project(Timeline("Master", Video(video)), video);
        var versions = new ProjectVersions(file);
        var prior = await versions.SaveAsync("live");
        File.Delete(Full(video.Path));
        var missing = new ProjectVersions(file with { Document = file.Document with { TimelineName = "Unsaved edits" } });
        await Assert.ThrowsAsync<InvalidDataException>(() => missing.SaveAsync("live"));
        await Assert.ThrowsAsync<InvalidDataException>(() => missing.FreezeAsync());
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => versions.SaveAsync("live", token: cancelled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => versions.OpenAsync(prior.Id, cancelled.Token));
        Assert.Empty(Directory.GetDirectories(Full("versions/queue")));
        Assert.Empty(Directory.GetFiles(Full("versions"), "*.tmp", SearchOption.AllDirectories));
        Assert.Equal(prior.Id, versions.References()["live"]);
        Assert.Equal(new VersionCleanup(0, 0, 0), versions.Collect());
        using var restored = await versions.OpenAsync(prior.Id);
        Assert.Equal("payload", QueuedText(restored));
    }

    [Fact]
    public async Task OnlyActiveMaterialPassesRequireTheirShaderIncludesDuringFreezing()
    {
        var shader = new ScriptAsset(Guid.NewGuid(), "Shader", "Base", "float a = 1;", [])
        {
            Path = "Assets/Mixed/Base.hlsl"
        };
        var optional = new ScriptAsset(Guid.NewGuid(), "Shader", "Bloom", "#include \"missing.hlsli\"", [])
        {
            Path = "Assets/Mixed/Bloom.hlsl"
        };
        var material = new MaterialAsset(Guid.NewGuid(), shader.Id)
        {
            Passes = [new(Guid.Empty), new(optional.Id) { EnabledBy = "BLOOM" }]
        };
        var layer = new Clip(Guid.NewGuid(), "Background", ClipKind.Shape, 0, 1)
        {
            Shape = new(),
            Effects = [new(Guid.NewGuid(), Guid.Empty) { Material = new(material.Id) }]
        };
        var file = Project(Timeline("Output", layer));
        ProjectVersions Versions(MaterialAsset asset) => new(file with
        {
            Document = file.Document with
            {
                Scripts = [shader, optional],
                Resources = [new(asset.Id, "Assets/Mixed/Layer.nvmat", JsonSerializer.Serialize(asset))]
            }
        });
        using var frozen = await Versions(material).FreezeAsync();
        Assert.Equal(shader.Id, Assert.Single(frozen.File.Document.Scripts).Id);
        await Assert.ThrowsAsync<InvalidDataException>(() => Versions(material with { Keywords = ["BLOOM"] }).FreezeAsync());
    }

    [Fact]
    public async Task RetainingCompletedOutputUsesOnlyFrozenDesignAndBytes()
    {
        var video = Media("movie.mp4", AssetKind.Video, "captured");
        var timeline = Timeline("Master", Video(video));
        var file = Project(timeline, video);
        var versions = new ProjectVersions(file);
        var accepted = await versions.SaveAsync("compare");
        using var frozen = await versions.FreezeAsync();
        Directory.Delete(Full("Assets"), recursive: true);
        timeline.Sequence.Tracks[0].Clips[0] = Video(video) with { Name = "Changed" };
        var output = await versions.RetainOutputAsync(frozen);
        Assert.Equal(accepted.Id, output.Id);
        Assert.Equal(accepted.Id, versions.ValidVersion());
        Assert.Equal(accepted.Id, versions.References()[ProjectVersions.OutputReference(timeline.Id)]);
        using var retained = await versions.OpenAsync(output.Id);
        Assert.Equal("captured", QueuedText(retained));
        Assert.NotEqual("Changed", retained.File.Document.Sequence.Tracks[0].Clips[0].Name);
        File.WriteAllText(AssetCatalog.Resolve(frozen.File, frozen.File.Document.Assets[0]), "modified after export");
        await Assert.ThrowsAsync<InvalidDataException>(() => versions.RetainOutputAsync(frozen));
        Assert.Equal(output.Id, versions.ValidVersion());
        Assert.Equal(output.Id, (await versions.RetainOutputAsync(retained)).Id);
        retained.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => versions.RetainOutputAsync(retained));
    }

    [Fact]
    public async Task ExternalOutputReferenceRecordsTheFrozenHashAndDoesNotArchiveLinkedMediaByDefault()
    {
        var source = Full("external.mp4");
        File.WriteAllText(source, "captured");
        var linked = new ProjectAsset(Guid.NewGuid(), AssetKind.Video, source, true);
        var versions = new ProjectVersions(Project(Timeline("Master", Video(linked)), linked));
        using var frozen = await versions.FreezeAsync();
        File.WriteAllText(source, "revision");
        var output = await versions.RetainOutputAsync(frozen);
        var dependency = output.Dependencies.Single(item => item.Id == linked.Id);
        Assert.False(dependency.Stored);
        Assert.Equal(source, dependency.Path);
        await Assert.ThrowsAsync<InvalidDataException>(() => versions.OpenAsync(output.Id));
        File.WriteAllText(source, "captured");
        using var retained = await versions.OpenAsync(output.Id);
        Assert.Equal("captured", QueuedText(retained));
    }

    [Fact]
    public async Task CollectionTraversesVariantBasesFromCurrentAndRetainedDesigns()
    {
        var source = Timeline("Source", new Clip(Guid.NewGuid(), "Shape", ClipKind.Shape, 0, 1) { Shape = new() });
        var project = Project(source);
        var versions = new ProjectVersions(project);
        var basis = await versions.SaveAsync("basis");
        var child = Timeline("Child") with { Variant = new(source.Id, basis.Id) };
        var variantVersions = new ProjectVersions(Project(child));
        var childVersion = await variantVersions.SaveAsync("child");
        versions.Release("basis");
        Assert.Equal(0, versions.Collect().Versions);
        versions.Release("child");
        var parent = Timeline("Parent") with { Variant = new(child.Id, childVersion.Id) };
        var parentVersions = new ProjectVersions(Project(parent));
        Assert.Equal(0, parentVersions.Collect().Versions);
        Assert.Equal(basis.Id, (await versions.VerifyAsync(basis.Id)).Id);
        Assert.Equal(2, versions.Collect().Versions);
    }

    [Fact]
    public async Task CorruptionTraversalAndUnverifiableReferencesFailClosed()
    {
        var media = Media("movie.mp4", AssetKind.Video, "retained");
        var versions = new ProjectVersions(Project(Timeline("Master", Video(media)), media));
        var saved = await versions.SaveAsync("live");
        await Assert.ThrowsAsync<InvalidDataException>(() => versions.ReadAsync("../../outside"));
        Assert.Throws<InvalidDataException>(() => versions.Retain("other", "../../outside"));
        var dependency = saved.Dependencies.Single(item => item.Kind == "Media");
        File.WriteAllText(Full($"versions/objects/{dependency.Hash}.blob"), "tampered");
        await Assert.ThrowsAsync<InvalidDataException>(() => versions.VerifyAsync(saved.Id));
        await Assert.ThrowsAsync<InvalidDataException>(() => versions.OpenAsync(saved.Id));
        Assert.Empty(Directory.GetDirectories(Full("versions/queue")));
        var manifest = Full($"versions/manifests/{saved.Id}.json");
        File.AppendAllText(manifest, " ");
        await Assert.ThrowsAsync<InvalidDataException>(() => versions.ReadAsync(saved.Id));
        Assert.Throws<InvalidDataException>(() => versions.Collect());
        Assert.True(File.Exists(manifest));
    }

    [Fact]
    public async Task CopyAndPersonalTemplateKeepTheirOwnVariantBasesButSkipQueuedWorkAndOldUnreferencedData()
    {
        var media = Media("original.mp4", AssetKind.Video, "first");
        var source = ProjectStore.Persist(Project(Timeline("Landscape", Video(media)), media));
        var variant = await CompositionVariants.CreateAsync(source, source.Document.TimelineId, "Portrait");
        var file = ProjectStore.Persist(source with { Document = variant });
        var version = new ProjectVersions(file);
        var output = await version.SaveAsync(ProjectVersions.OutputReference(variant.TimelineId));
        var older = await new ProjectVersions(file with { Document = variant with { Width = 988 } }).SaveAsync("test");
        version.Release("test");
        using var queued = await version.FreezeAsync();
        var copy = ProjectCreationService.Create(root.FullName, file.Document with { Name = "Tour" }, file);
        var catalog = new LibraryCatalog(root.FullName);
        var package = catalog.SaveTemplate("Intro", file);
        var fromTemplate = catalog.CreateProject(package, root.FullName, "Season");
        var copyVersions = new ProjectVersions(copy);
        Assert.Equal(output.Id, copyVersions.ValidVersion());
        Assert.Null(new ProjectVersions(fromTemplate).ValidVersion());
        var sourceBlob = output.Dependencies.Single(item => item.Kind == "Media");
        File.WriteAllText(Full(media.Path), "changed");
        File.WriteAllText(Full($"versions/objects/{sourceBlob.Hash}.blob"), "corrupted");
        using (var replay = await copyVersions.OpenAsync(output.Id))
        {
            Assert.Equal("first", QueuedText(replay));
        }
        foreach (var clone in new[] { copy, fromTemplate })
        {
            var versions = new ProjectVersions(clone);
            var basis = clone.Document.Timelines.Single(t => t.Variant is not null).Variant!.BaseVersion;
            Assert.Equal(source.Document.TimelineId, (await versions.VerifyAsync(basis)).TimelineId);
            Assert.False(File.Exists(Path.Combine(clone.DirectoryPath, "versions", "manifests", older.Id + ".json")));
            var queue = Path.Combine(clone.DirectoryPath, "versions", "queue");
            if (Directory.Exists(queue))
            {
                Assert.Empty(Directory.EnumerateDirectories(queue));
            }
            var refreshed = await CompositionVariants.RefreshAsync(clone);
            Assert.Empty(refreshed.Conflicts);
            Assert.Empty(refreshed.Failures);
        }
    }

    private string Full(string relative) => Path.Combine(root.FullName, relative);

    private ProjectAsset Media(string name, AssetKind kind, string content)
    {
        Directory.CreateDirectory(Full("Assets/Mixed"));
        var relative = "Assets/Mixed/" + name;
        File.WriteAllText(Full(relative), content);
        return new(Guid.NewGuid(), kind, relative, false);
    }

    private ProjectFile Project(TimelineDocument timeline, params ProjectAsset[] assets) =>
        new(Full("show.nvproj"), ProjectDocument.CreateDefault("Show") with
        {
            TimelineId = timeline.Id,
            TimelineName = timeline.Name,
            Timelines = [timeline],
            Sequence = timeline.Sequence,
            Assets = assets
        });

    private static TimelineDocument Timeline(string name, params Clip[] clips) =>
        new(Guid.NewGuid(), name, $"Assets/Mixed/{name}.nvtimeline", 1920, 1080, new(60))
        {
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = clips }] }
        };

    private static Clip Nested(TimelineDocument source) =>
        new(Guid.NewGuid(), source.Name, ClipKind.Composition, 0, 3) { CompositionId = source.Id };

    private static Clip Video(ProjectAsset source) =>
        new(Guid.NewGuid(), source.Name, ClipKind.Video, 0, 2) { AssetId = source.Id };

    private static string QueuedText(VersionSnapshot snapshot) =>
        File.ReadAllText(AssetCatalog.Resolve(snapshot.File, Assert.Single(snapshot.File.Document.Assets)));

    public void Dispose() => root.Delete(recursive: true);
}
