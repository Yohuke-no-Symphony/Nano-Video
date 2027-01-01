using System.Text.Json;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Tests;

public sealed class FontReferenceTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-font-reference-");

    [Fact]
    public async Task OnlyExplicitFontOverridesKeepAnOldStyleFontAlive()
    {
        var old = Guid.NewGuid();
        var current = DefaultFonts.SerifId;
        var styleId = Guid.NewGuid();
        var snapshot = new TextStyle { FontAssetId = old, Color = 0xFFAABBCC };
        var text = TextStyles.Apply(new("AB"), snapshot, styleId);
        text = TextStyles.Change(text, snapshot, [nameof(TextStyle.Color)], 0, 1);
        var style = new ProjectResource(styleId, "Assets/Title.nvstyle",
            JsonSerializer.Serialize(new TextStyleAsset(styleId, new() { FontAssetId = current })));
        var file = Project(text, style);
        Assert.False(ResourceReferences.IsReferenced(file.Document, old));
        Assert.DoesNotContain(AssetDatabase.TimelineUsages(file.Document.Timelines.Single()), usage => usage.AssetId == old);
        var explicitFont = TextStyles.Change(text, snapshot, [nameof(TextStyle.FontAssetId)], 1, 2);
        var other = Project(explicitFont, style);
        Assert.True(ResourceReferences.IsReferenced(other.Document, old));
        Assert.Contains(AssetDatabase.TimelineUsages(other.Document.Timelines.Single()), usage => usage.AssetId == old);
        var saved = ProjectStore.Persist(file);
        Assert.Contains(saved.Document.Resources, resource => resource.Id == current);
        Assert.DoesNotContain(saved.Document.Resources, resource => resource.Id == DefaultFonts.SansId);
        var selected = AssetPackage.Select(saved, [saved.Document.TimelineId]);
        Assert.Contains(selected, item => item.Id == current);
        Assert.DoesNotContain(selected, item => item.Id == old);
        var versions = new ProjectVersions(saved);
        var version = await versions.SaveAsync("title", CancellationToken.None);
        Assert.Contains(version.Dependencies, item => item.Id == current);
        Assert.DoesNotContain(version.Dependencies, item => item.Id == old);
        using var frozen = await versions.OpenAsync(version.Id, CancellationToken.None);
        Assert.Equal(current, TextStyles.Resolve(text, frozen.File.Document.Resources).FontAssetId);
    }

    [Fact]
    public void DefaultFontIsStagedOnDemandWithoutReplacingAnExistingFileOrRepairingMissingLinks()
    {
        var font = DefaultFonts.Resources.Single(item => item.Id == DefaultFonts.SansId);
        var file = Project(new("Title") { FontAssetId = font.Id });
        var occupied = AssetDisk.Resolve(root.FullName, font.Path);
        Directory.CreateDirectory(Path.GetDirectoryName(occupied)!);
        File.WriteAllText(occupied, "original");
        using (var canceled = ProjectWritePlan.Prepare(file))
        {
            var staged = Assert.Single(canceled.Result.Document.Resources);
            Assert.NotEqual(font.Path, staged.Path);
            Assert.False(File.Exists(AssetDisk.Resolve(root.FullName, staged.Path)));
        }
        var saved = ProjectStore.Persist(file);
        var asset = Assert.Single(saved.Document.Resources);
        Assert.Equal(font.Id, asset.Id);
        var target = AssetDisk.Resolve(root.FullName, asset.Path);
        Assert.True(File.Exists(target + ".meta"));
        Assert.Equal(new FileInfo(DefaultFonts.PathFor(font.Id)!).Length, new FileInfo(target).Length);
        Assert.Equal("original", File.ReadAllText(occupied));
        var opened = ProjectStore.Open(saved.Path);
        Assert.Single(opened.Document.Resources, r => r.Id == font.Id);
        File.Delete(target);
        var missing = ProjectStore.Persist(opened);
        Assert.True(missing.Document.Resources.Single(item => item.Id == font.Id).Missing);
        Assert.False(File.Exists(target));
    }

    [Fact]
    public async Task FreezingUnsavedTextKeepsBundledBytesOutOfTheWorkingDirectory()
    {
        var file = Project(new("标题") { FontAssetId = DefaultFonts.SansId });
        using var snapshot = await new ProjectVersions(file).FreezeAsync();
        snapshot.Verify();
        var font = Assert.Single(snapshot.File.Document.Resources);
        Assert.Equal(DefaultFonts.SansId, font.Id);
        Assert.True(File.Exists(AssetDisk.Resolve(snapshot.File.DirectoryPath, font.Path)));
        Assert.False(File.Exists(AssetDisk.Resolve(file.DirectoryPath, font.Path)));
    }

    [Fact]
    public void CopyingAPackageRemapsTheStyleAndSelectedCharacterFontTogether()
    {
        var styleId = Guid.NewGuid();
        var style = new TextStyle { FontAssetId = DefaultFonts.SansId };
        var text = TextStyles.Apply(new("AB"), style, styleId);
        text = TextStyles.SetFont(text, DefaultFonts.SerifId, [], 0, 1);
        var source = ProjectStore.Persist(Project(text, new ProjectResource(styleId, "Assets/Title.nvstyle",
            JsonSerializer.Serialize(new TextStyleAsset(styleId, style)))));
        var archive = Path.Combine(root.FullName, "Title.nvpackage");
        AssetPackage.Export(source, [source.Document.TimelineId], archive);
        var target = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Copy"));
        var review = AssetPackage.Open(archive).Review(target);
        using var plan = review.Prepare(review.Items.ToDictionary(item => item.Id, _ => AssetImportAction.Copy));
        var copy = ProjectStore.Open(plan.Commit().Path);
        var ids = plan.ImportedAssets;
        var timeline = copy.Document.Timelines.Single(item => item.Id == ids[source.Document.TimelineId]);
        var title = timeline.Sequence.Tracks.Single().Clips.Single().Text!;
        Assert.Equal(ids[styleId], title.StyleId);
        var resolved = TextStyles.Resolve(title, copy.Document.Resources);
        Assert.Equal(ids[DefaultFonts.SerifId], TextStyles.At(resolved, 0).FontAssetId);
        Assert.Equal(ids[DefaultFonts.SansId], TextStyles.At(resolved, 1).FontAssetId);
        foreach (var font in DefaultFonts.Resources)
        {
            Assert.NotEqual(font.Id, ids[font.Id]);
            var duplicate = copy.Document.Resources.Single(item => item.Id == ids[font.Id]);
            Assert.True(File.Exists(AssetDisk.Resolve(copy.DirectoryPath, duplicate.Path)));
        }
    }

    [Fact]
    public void MovingAFontWithMetadataKeepsItsReferenceAndNeverCreatesASecondCopy()
    {
        var id = DefaultFonts.SansId;
        var file = ProjectStore.Persist(Project(new("AB") { FontAssetId = id }));
        var original = AssetCatalog.ResolveFont(file.Document, root.FullName, id)!;
        var folder = Directory.CreateDirectory(Path.Combine(root.FullName, "Assets", "Type"));
        var moved = Path.Combine(folder.FullName, "Title.ttf");
        File.Move(original, moved);
        File.Move(original + ".meta", moved + ".meta");
        var saved = ProjectStore.Persist(AssetDatabase.Refresh(file));
        var reopened = ProjectStore.Open(saved.Path);
        var font = Assert.Single(reopened.Document.Resources);
        Assert.Equal(id, font.Id);
        Assert.Equal(moved, AssetCatalog.ResolveFont(reopened.Document, root.FullName, id));
        Assert.False(File.Exists(original));
        var missing = reopened.Document with { Resources = [font with { Missing = true }] };
        Assert.Null(AssetCatalog.ResolveFont(missing, root.FullName, id));
        Assert.Equal(DefaultFonts.PathFor(id), AssetCatalog.ResolveFont(missing, root.FullName, null));
    }

    private ProjectFile Project(TextLayer text, params ProjectResource[] resources)
    {
        var clip = new Clip(Guid.NewGuid(), "title", ClipKind.Text, 0, 1) { Text = text };
        var document = ProjectDocument.CreateDefault("show") with
        {
            Resources = resources,
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "text", TrackKind.Standard) { Clips = [clip] }] }
        };
        return TimelineFiles.Prepare(new(Path.Combine(root.FullName, "show.nvproj"), document));
    }

    public void Dispose() => root.Delete(true);
}
