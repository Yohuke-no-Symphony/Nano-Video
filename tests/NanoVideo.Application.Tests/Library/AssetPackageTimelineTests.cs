using System.IO.Compression;
using System.Text.Json;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Tests.Library;

public sealed class AssetPackageTimelineTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-package-timelines-");
    private string Archive => Path.Combine(root.FullName, "Selection.nvpackage");

    [Fact]
    public void CopyingNestedBoardsRelocatesDefaultMediaAndInstanceReferences()
    {
        var image = Path.Combine(root.FullName, "variable.png");
        File.WriteAllBytes(image, [0, 1, 2, 3]);
        var asset = new ProjectAsset(Guid.NewGuid(), AssetKind.Image, image);
        var texture = new TimelineVariable(Guid.NewGuid(), "Texture", BlackboardKind.Asset, new() { AssetId = asset.Id })
        {
            AssetKind = AssetKind.Image
        };
        var child = FixtureMedia.Create(root.FullName, ProjectDocument.CreateDefault("Overlay") with
        {
            Assets = [asset], Sequence = new() { Blackboard = new() { Variables = [texture] } }
        });
        var instance = new Clip(Guid.NewGuid(), "Transition", ClipKind.Composition, 0, 2)
        {
            CompositionId = child.Document.TimelineId,
            BlackboardInputs = new() { [texture.Id] = texture.DefaultValue }
        };
        var variable = texture with { Id = Guid.NewGuid(), Name = "Poster" };
        var main = TimelineFiles.Create(child.Document, "Show") with
        {
            Sequence = new()
            {
                Tracks = [new(Guid.NewGuid(), "Overlay", TrackKind.Standard) { Clips = [instance] }],
                Blackboard = new()
                {
                    Variables = [variable], Bindings = [new(variable.Id, new(new(instance.Id, TimelineBlackboard.Key(texture.Id))))]
                }
            }
        };
        var file = ProjectStore.Persist(child with { Document = main });
        Assert.True(ProjectReferences.UsesAsset(main, asset.Id));
        var manifest = AssetPackage.Export(file, [main.TimelineId], Archive);
        Assert.Contains(manifest.Files, f => f.Id == asset.Id);
        Directory.Delete(file.DirectoryPath, true);
        var review = AssetPackage.Open(Archive).Review(Create("Consumer"));
        using var plan = review.Prepare(review.Items.ToDictionary(i => i.Id, _ => AssetImportAction.Copy));
        var result = ProjectStore.Open(plan.Commit().Path).Document;
        var imported = result.Timelines.Single(t => t.Id == plan.ImportedAssets[main.TimelineId]);
        var clip = imported.Sequence.Tracks[0].Clips[0];
        var source = result.Timelines.Single(t => t.Id == clip.CompositionId);
        var input = Assert.Single(source.Sequence.Blackboard.Variables);
        Assert.NotEqual(texture.Id, input.Id);
        var copy = plan.ImportedAssets[asset.Id];
        Assert.NotEqual(asset.Id, copy);
        Assert.Equal(copy, input.DefaultValue.AssetId);
        Assert.Equal(copy, clip.BlackboardInputs[input.Id].AssetId);
        Assert.Equal(copy, imported.Sequence.Blackboard.Bound(new(clip.Id, TimelineBlackboard.Key(input.Id)))?.DefaultValue.AssetId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ImportedVariantsRetainTheirSourcesHistoricalEditsAndRefreshAfterTheProducerIsGone(bool copy)
    {
        var source = await Variant();
        var variantId = source.Document.TimelineId;
        var local = source.Document.Timelines.Single(line => line.Id == variantId);
        var lineage = local.Variant!;
        var manifest = AssetPackage.Export(source, [variantId], Archive);
        Assert.Contains(manifest.Files, item => item.Id == lineage.SourceId && !item.IsRoot);
        Directory.Delete(source.DirectoryPath, true);
        var target = Create("Target");
        var review = AssetPackage.Open(Archive).Review(target);
        var choices = review.Items.ToDictionary(item => item.Id, item => copy ? AssetImportAction.Copy : item.Suggested);
        var before = Directory.GetFiles(target.DirectoryPath, "*", SearchOption.AllDirectories).Order().ToArray();
        using (var aborted = review.Prepare(choices))
        {
            Assert.Throws<IOException>(() => aborted.Commit(path =>
            {
                if (path == target.Path)
                {
                    throw new IOException("before manifest");
                }
            }));
        }
        Assert.Equal(before, Directory.GetFiles(target.DirectoryPath, "*", SearchOption.AllDirectories).Order());
        using var plan = review.Prepare(choices);
        var result = ProjectStore.Open(plan.Commit().Path);
        File.Delete(Archive);
        Assert.Equal(target.Document.TimelineId, result.Document.TimelineId);
        var imported = result.Document.Timelines.Single(line => line.Id == plan.ImportedAssets[variantId]);
        var sourceId = plan.ImportedAssets[lineage.SourceId];
        Assert.Equal(sourceId, imported.Variant!.SourceId);
        Assert.Equal(copy, imported.Id != variantId);
        Assert.Equal(copy, sourceId != lineage.SourceId);
        var versions = new ProjectVersions(result);
        versions.Collect();
        var retained = Assert.Single(imported.Variant.Unmatched);
        _ = await versions.VerifyAsync(retained.BaseVersion);
        _ = await versions.VerifyAsync(imported.Variant.BaseVersion);
        var check = await CompositionVariants.CheckAsync(result, imported.Id);
        // Moving the snapshot to another project can change the version hash without changing a field.
        Assert.Empty(check.Conflicts);
        Assert.All(check.Changes, change => Assert.Equal("Version", change.Id));
        var clip = imported.Sequence.Tracks[0].Clips[0];
        var recovered = CompositionVariants.Recover(result.Document, imported.Id, retained.Id, clip.Id);
        var restored = recovered.Timelines.Single(line => line.Id == imported.Id).Sequence.Tracks[0].Clips[0];
        Assert.True(restored.Text!.Italic);
        Assert.Equal("Replacement", restored.Name);

        var edited = result.Document.Timelines.Select(line => line.Id == sourceId
            ? Replace(line, layer => layer with { Name = "New name" }) : line).ToArray();
        result = result with { Document = result.Document with { Timelines = edited } };
        var update = await CompositionVariants.CheckAsync(result, imported.Id);
        Assert.True(update.CanApply);
        var refreshed = await CompositionVariants.ApplyAsync(result, update);
        Assert.Equal("New name", refreshed.Timelines.Single(line => line.Id == imported.Id).Sequence.Tracks[0].Clips[0].Name);
    }

    [Fact]
    public async Task APackageCannotSilentlyDiscardUnmatchedEditBaselines()
    {
        var source = await Variant();
        var id = source.Document.TimelineId;
        var variant = source.Document.Timelines.Single(line => line.Id == id).Variant!;
        AssetPackage.Export(source, [id], Archive);
        var missing = Assert.Single(variant.Unmatched).BaseVersion;
        using (var archive = ZipFile.Open(Archive, ZipArchiveMode.Update))
        {
            archive.GetEntry($"versions/manifests/{missing}.json")!.Delete();
        }
        Assert.Throws<InvalidDataException>(() => AssetPackage.Open(Archive));
        var original = File.ReadAllBytes(Archive);
        var missingFile = Directory.GetFiles(source.DirectoryPath, missing + ".json", SearchOption.AllDirectories).Single();
        File.Delete(missingFile);
        Assert.Throws<InvalidDataException>(() => AssetPackage.Export(source, [id], Archive, overwrite: true));
        Assert.Equal(original, File.ReadAllBytes(Archive));
    }

    [Fact]
    public void ASelectedTimelineCanUseADifferentImageAlreadyInTheTarget()
    {
        var source = WithImage("Source", out var artwork);
        var image = new Clip(Guid.NewGuid(), "Poster", ClipKind.Image, 0, 1) { AssetId = artwork.Id };
        var sequence = new TimelineSequence
        {
            Tracks = [new(Guid.NewGuid(), "Poster", TrackKind.Standard) { Clips = [image] }]
        };
        source = ProjectStore.Persist(source with { Document = source.Document with { Sequence = sequence } });
        var id = source.Document.TimelineId;
        AssetPackage.Export(source, [id], Archive, includeDependencies: false);
        var target = WithImage("Target", out var replacement);
        var review = AssetPackage.Open(Archive).Review(target);
        var choices = review.Items.ToDictionary(item => item.Id, item => item.Suggested);
        Assert.Equal(artwork.Id, Assert.Single(review.MissingDependencies(choices)));
        Assert.Throws<InvalidDataException>(() => review.WithReplacements(new Dictionary<Guid, Guid>
        {
            [artwork.Id] = target.Document.TimelineId
        }));
        var accepted = review.WithReplacements(new Dictionary<Guid, Guid> { [artwork.Id] = replacement.Id });
        Assert.Empty(accepted.MissingDependencies(choices));
        using var plan = accepted.Prepare(choices);
        var document = ProjectStore.Open(plan.Commit().Path).Document;
        var clip = document.Timelines.Single(item => item.Id == id).Sequence.Tracks[0].Clips[0];
        Assert.Equal(image.Id, clip.Id);
        Assert.Equal(replacement.Id, clip.AssetId);
        Assert.Equal(replacement.Id, Assert.Single(document.Assets).Id);
    }

    [Fact]
    public void BrowsingMissingFilesDoesNotPreventExportingAnotherSelection()
    {
        var source = WithImage("Source", out var image);
        File.Delete(AssetCatalog.Resolve(source, image));
        var browse = AssetPackage.Browse(source);
        Assert.Equal(-1, browse.Single(item => item.Id == image.Id).Length);
        Assert.Throws<InvalidDataException>(() => AssetPackage.Export(source, [image.Id], Archive));
        var manifest = AssetPackage.Export(source, [source.Document.TimelineId], Archive);
        Assert.DoesNotContain(manifest.Files, item => item.Id == image.Id);
    }

    [Fact]
    public void FolderAndTimelineSelectionKeepsEmptyFoldersMediaFontsStylesAndByteContent()
    {
        var source = Create("Source");
        var folder = Directory.CreateDirectory(Path.Combine(source.DirectoryPath, "Assets", "Items"));
        folder.CreateSubdirectory("Empty");
        var media = folder.CreateSubdirectory("Nested");
        foreach (var name in new[] { "Audio.wav", "Events.mid", "Footage.mov", "Title.ttf", "Lookup.csv" })
        {
            File.WriteAllBytes(Path.Combine(media.FullName, name), [4, 9, 10]);
        }
        File.WriteAllText(Path.Combine(media.FullName, "Score.nvasset"),
            """{"TypeId":"NanoVideo.EventScore","Data":{"DurationSeconds":2,"TrackNames":[],"Notes":[],"BarCount":1}}""");
        source = AssetDatabase.Refresh(source);
        var font = source.Document.Resources.Single(item => item.IsFont);
        var style = new TextStyleAsset(Guid.NewGuid(), new() { FontAssetId = font.Id, Family = font.Id.ToString() });
        File.WriteAllText(Path.Combine(folder.FullName, "Title.nvstyle"), JsonSerializer.Serialize(style));
        source = ProjectStore.Persist(AssetDatabase.Refresh(source));
        var group = source.Document.Folders.Single(item => item.Name == "Items");
        var manifest = AssetPackage.Export(source, [group.Id, source.Document.TimelineId], Archive,
            includeDependencies: false);
        Assert.Empty(manifest.External);
        Assert.Equal(2, manifest.Files.Count(item => item.Kind == "Midi"));
        Assert.All(manifest.Files, item => Assert.True(item.IsRoot));
        var target = Create("Target");
        Directory.CreateDirectory(Path.Combine(target.DirectoryPath, "Assets", "Items"));
        target = ProjectStore.Persist(AssetDatabase.Refresh(target));
        var review = AssetPackage.Open(Archive).Review(target);
        Assert.Equal("Assets/Items 2", review.Items.Single(item => item.Id == group.Id).TargetPath);
        var choices = review.Items.ToDictionary(item => item.Id, _ => AssetImportAction.Copy);
        using var plan = review.Prepare(choices);
        var result = ProjectStore.Open(plan.Commit().Path);
        var copy = result.Document.Resources.Single(item => item.Extension == ".nvstyle");
        var styleCopy = JsonSerializer.Deserialize<TextStyleAsset>(copy.Source)!;
        Assert.Equal(copy.Id, styleCopy.Id);
        Assert.Equal(plan.ImportedAssets[font.Id], styleCopy.Style.FontAssetId);
        Assert.Equal(font.Id.ToString(), styleCopy.Style.Family);
        Assert.Equal(4, result.Document.Assets.Length);
        Assert.True(Directory.Exists(Path.Combine(result.DirectoryPath, "Assets", "Items 2", "Empty")));
        foreach (var item in result.Document.Assets)
        {
            Assert.StartsWith("Assets/Items 2/Nested/", item.Path);
            var expected = Path.Combine(media.FullName, Path.GetFileName(item.Path));
            Assert.Equal(File.ReadAllBytes(expected), File.ReadAllBytes(AssetCatalog.Resolve(result, item)));
        }
        Assert.False(TimelineFiles.HasExternalChanges(result));
    }

    [Fact]
    public async Task FrozenBaselinesDiscloseCodeEvenWithoutAStandaloneScriptEntry()
    {
        var source = Create("Code");
        var helper = new ScriptAsset(Guid.NewGuid(), "Code", "Helper", "public class Helper { }", [])
        {
            Path = "Assets/Helper.cs", TypeName = "Helper"
        };
        source = ProjectStore.Persist(source with { Document = source.Document with { Scripts = [helper] } });
        var variant = await CompositionVariants.CreateAsync(source, source.Document.TimelineId, "Vertical");
        var manifest = AssetPackage.Export(source with { Document = variant }, [variant.TimelineId], Archive);
        Assert.DoesNotContain(manifest.Files, item => item.Kind == "Script");
        Assert.True(AssetPackage.Open(Archive).ContainsCode);
    }

    [Fact]
    public void NamedRangesAndAliasesCanChangeWithoutRewritingSourceMedia()
    {
        var source = WithImage("Source", out var media);
        AssetPackage.Export(source, [media.Id], Archive);
        var first = AssetPackage.Open(Archive).Review(Create("Target"));
        using var import = first.Prepare(first.Items.ToDictionary(item => item.Id, item => item.Suggested));
        var target = ProjectStore.Open(import.Commit().Path);
        var range = new NamedSubclip(Guid.NewGuid(), "Clip", new(media.Id, 1, 2));
        source = source with
        {
            Document = source.Document with { Assets = [media with { Alias = "Cover" }], Subclips = [range] }
        };
        AssetPackage.Export(source, [media.Id], Archive, overwrite: true);
        var review = AssetPackage.Open(Archive).Review(target);
        Assert.Equal(AssetImportAction.Update, review.Items.Single(item => item.Id == media.Id).Suggested);
        using var plan = review.Prepare(review.Items.ToDictionary(item => item.Id, item => item.Suggested));
        Assert.Empty(plan.ReplacedAssets);
        var updated = ProjectStore.Open(plan.Commit().Path).Document;
        Assert.Equal("Cover", updated.Assets.Single().Alias);
        Assert.Equal(range, Assert.Single(updated.Subclips));
    }

    private ProjectFile WithImage(string name, out ProjectAsset image)
    {
        var file = Create(name);
        var path = Path.Combine(root.FullName, name + ".png");
        File.WriteAllBytes(path, [1, 2, 3]);
        return ProjectStore.Persist(AssetCatalog.Import(file, path, out image, null, default));
    }

    private async Task<ProjectFile> Variant()
    {
        var title = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, 2) { Text = new("Original") };
        var sequence = new TimelineSequence
        {
            Tracks = [new(Guid.NewGuid(), "Title", TrackKind.Standard) { Clips = [title] }]
        };
        var source = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Producer") with { Sequence = sequence });
        var document = await CompositionVariants.CreateAsync(source, source.Document.TimelineId, "Vertical");
        var lines = document.Timelines.Select(line => line.Id == document.TimelineId
            ? Replace(line, clip => clip with { Text = clip.Text! with { Italic = true } })
            : Replace(line, clip => clip with { Id = Guid.NewGuid(), Name = "Replacement", Text = new("New") })).ToArray();
        source = source with
        {
            Document = document with
            {
                Timelines = lines, Sequence = lines.Single(line => line.Id == document.TimelineId).Sequence
            }
        };
        var update = await CompositionVariants.CheckAsync(source, document.TimelineId);
        var conflict = Assert.Single(update.Conflicts);
        var decision = CompositionVariants.Resolve(update, new Dictionary<string, VariantResolution>
        {
            [conflict.Id] = new(VariantChoice.Source)
        });
        var applied = await CompositionVariants.ApplyAsync(source, decision);
        return ProjectStore.Persist(source with { Document = applied });
    }

    private static TimelineDocument Replace(TimelineDocument line, Func<Clip, Clip> change)
    {
        var track = line.Sequence.Tracks[0];
        return line with { Sequence = line.Sequence with { Tracks = [track with { Clips = [change(track.Clips[0])] }] } };
    }

    private ProjectFile Create(string name) => ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault(name));

    public void Dispose() => root.Delete(true);
}
