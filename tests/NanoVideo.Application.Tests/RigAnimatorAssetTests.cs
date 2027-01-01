using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Tests;

public sealed class RigAnimatorAssetTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-motion-");
    private readonly Guid rig = Guid.NewGuid();
    private readonly Guid action = Guid.NewGuid();
    private readonly Guid legacy = Guid.NewGuid();
    private readonly Guid controller = Guid.NewGuid();

    private ProjectFile Create()
    {
        var bone = new RigBone(Guid.NewGuid(), "Arm", new(2, 2), 8);
        var skeleton = new RigAsset(rig, 32, 32) { Bones = [bone] };
        var animation = new RigAnimation(action, rig, 2, [new(RigChannels.Rotation(bone.Id), [new(0, 15)])]);
        var a = new RigState(Guid.NewGuid(), "A", action);
        var b = new RigState(Guid.NewGuid(), "B", legacy);
        var animator = new RigAnimator(controller, rig, 2,
        [
            new(Guid.NewGuid(), "Base", a.Id, [a, b], [new(a.Id, b.Id, 1, .2)]),
            new(Guid.NewGuid(), "Accent", b.Id, [b], []) { Additive = true, Weight = .4 }
        ]);
        var source = JsonNode.Parse(RigResources.Write(animator))!;
        source["Icon"] = "Motion";
        source["FutureField"] = action.ToString();
        var project = ProjectDocument.CreateDefault("Motion") with
        {
            Resources =
            [
                new(rig, "Assets/arm.nvrig", JsonSerializer.Serialize(skeleton)),
                new(legacy, "Assets/legacy.nvanim", JsonSerializer.Serialize(animation with { Id = legacy })),
                new(action, "Assets/play.nvanim", RigResources.Write(animation)),
                new(controller, "Assets/layers.nvcontroller", source.ToJsonString())
            ]
        };
        return ProjectStore.Open(ProjectCreationService.Create(root.FullName, project).Path);
    }

    [Fact]
    public void MotionReaderRejectsUnrelatedTypesAndMismatchedEmbeddedIdentity()
    {
        var info = new AssetInfo(action, "Run", AssetType.DataAsset, "Assets/Run.nvanim", Guid.Empty, "Assets")
        {
            DataType = RigAnimation.TYPE_ID
        };
        var bytes = System.Text.Encoding.UTF8.GetBytes(RigResources.Write(new RigAnimation(legacy, rig, 1, [])));
        var catalog = new AssetReader(new([info], []), request =>
            new(bytes.AsSpan((int)request.Offset, request.Count).ToArray(), bytes.Length));
        var generic = info with { DataType = "Show.Color" };
        Assert.False(AssetReader.Supports(generic, typeof(RigAnimation)));
        Assert.False(AssetReader.Supports(generic, typeof(RigAnimator)));
        Assert.Empty(catalog.FindAssets<DataAsset>());
        Assert.False(catalog.TryLoadAsset<DataAsset>(action, out _));
        Assert.False(catalog.TryLoadAsset<RigAnimator>(action, out _));
        Assert.False(catalog.TryLoadAsset<RigAnimation>(action, out _));
        Assert.False(catalog.TryLoadAsset<DataAssetDocument>(action, out _));
    }

    [Fact]
    public void CatalogReadsBothFormatsAndRecoversEmbeddedIdsWithoutMetadata()
    {
        var file = Create();
        var database = AssetDatabase.Open(file);
        Assert.Equal(controller, Assert.Single(database.FindAssets<RigAnimator>()));
        Assert.Equal(2, database.FindAssets<RigAnimation>().Length);
        Assert.Equal(3, database.FindAssets("t:DataAsset").Length);
        Assert.Equal(2, database.FindAssets("ext:nvanim").Length);
        Assert.Equal(controller, Assert.Single(database.FindAssets("t:RigAnimator")));
        Assert.Equal(2, database.FindAssets("t:NanoVideo.RigAnimation").Length);
        Assert.Contains(legacy, database.FindAssets("t:file"));
        Assert.Contains(action, database.FindAssets("t:Resource"));
        Assert.Equal(AssetType.DataAsset, database.GetAssetInfo(controller)!.Type);
        Assert.Equal(RigAnimator.TYPE_ID, database.GetAssetInfo(controller)!.DataType);
        Assert.Equal(RigAnimation.TYPE_ID, database.GetAssetInfo(legacy)!.DataType);
        Assert.Null(database.LoadAsset<RigAnimation>(controller));
        Assert.Equal(Guid.Empty, database.GetReference<RigAnimator>(legacy).Id);
        Assert.Equal(2, database.GetReference<RigAnimator>(controller).Load(database)!.Layers.Length);
        Assert.Equal(action, database.LoadAsset<RigAnimation>(action)!.Id);
        Assert.Equal(legacy, database.LoadAsset<RigAnimation>(legacy)!.Id);
        Assert.Equal(legacy, database.LoadAsset<ProjectResource>(legacy)!.Id);
        Assert.Equal("Motion", database.LoadAsset<DataAssetDocument>(controller)!.Icon);
        Assert.Equal(3, database.GetDependencies(controller, false).Length);
        Assert.Contains(controller, database.GetReferences(legacy));
        Assert.True(ResourceReferences.IsReferenced(file.Document, action));

        var outside = new RigAnimation(Guid.NewGuid(), rig, 1, []);
        var added = new RigAnimator(Guid.NewGuid(), rig, 1, [new(Guid.NewGuid(), "Extra", outside.Id,
            [new(outside.Id, "Added", outside.Id)], [])]);
        File.WriteAllText(Path.Combine(file.DirectoryPath, "Assets", "new.nvanim"), RigResources.Write(outside));
        File.WriteAllText(Path.Combine(file.DirectoryPath, "Assets", "new.nvcontroller"), RigResources.Write(added));
        var scanned = AssetDatabase.Refresh(file);
        Assert.Contains(scanned.Document.Resources, item => item.Id == outside.Id && item.IsText);
        Assert.Contains(scanned.Document.Resources, item => item.Id == added.Id && item.IsText);
        var before = Path.Combine(file.DirectoryPath, "Assets", "new.nvcontroller");
        File.Move(before, Path.Combine(file.DirectoryPath, "Assets", "renamed.nvcontroller"));
        var renamed = AssetDatabase.Refresh(scanned);
        Assert.Equal("Assets/renamed.nvcontroller", renamed.Document.Resources.Single(item => item.Id == added.Id).Path);
        Assert.Equal(outside.Id, RigResources.Get<RigAnimator>(renamed.Document, added.Id).Layers[0].States[0].AnimationId);
    }

    [Fact]
    public void LegacyLayersOpenAsTimedAndKeepTheirMotionReferencesAfterSaving()
    {
        var source = Create().Document.Resources.Single(RigResources.IsAnimator);
        var data = JsonNode.Parse(source.Source)!["Data"]!.AsObject();
        data.Remove("Parameters");
        foreach (var layer in data["Layers"]!.AsArray())
        {
            layer!.AsObject().Remove("Mode");
        }
        var raw = data.ToJsonString();
        var controller = RigResources.Read<RigAnimator>(source with { Source = raw });
        Assert.Empty(controller.Parameters);
        Assert.All(controller.Layers, layer => Assert.Equal(RigLayerMode.Timed, layer.Mode));
        var written = RigResources.Write(controller, raw);
        Assert.Equal(RigAnimator.TYPE_ID, DataAssetDocument.Parse(written)!.TypeId);
        Assert.Equal([rig, action, legacy], RigResources.Dependencies(source with { Source = written }));
    }

    [Fact]
    public void EditingTheControllerRetainsUnknownEnvelopeAndNestedFields()
    {
        var file = Create();
        var source = file.Document.Resources.Single(r => r.Id == controller);
        var envelope = JsonNode.Parse(source.Source)!;
        envelope["Data"]!["Producer"] = "Other";
        envelope["Data"]!["Layers"]![0]!["States"]![1]!["Future"] = true;
        var original = envelope.ToJsonString();
        var value = RigResources.Read<RigAnimator>(source with { Source = original });
        var edited = value with { Duration = 5 };
        var written = JsonNode.Parse(RigResources.Write(edited, original))!;
        Assert.Equal(action.ToString(), written["FutureField"]!.GetValue<string>());
        Assert.Equal("Other", written["Data"]!["Producer"]!.GetValue<string>());
        Assert.True(written["Data"]!["Layers"]![0]!["States"]![1]!["Future"]!.GetValue<bool>());
        Assert.Equal(5, written["Data"]!["Duration"]!.GetValue<int>());
    }

    [Fact]
    public void CopyRemapsAssetReferencesButKeepsStateKeysIconAndUnknownFields()
    {
        var file = Create();
        var path = Path.Combine(root.FullName, "motions.nvpackage");
        var manifest = AssetPackage.Export(file, [controller], path);
        Assert.Equal(3, manifest.Files.Count(item => item.Kind == nameof(AssetType.DataAsset)));
        var target = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Import"));
        var review = AssetPackage.Open(path).Review(target);
        using var plan = review.Prepare(review.Items.ToDictionary(item => item.Id, _ => AssetImportAction.Copy));
        var assets = plan.ImportedAssets;
        var document = ProjectStore.Open(plan.Commit().Path).Document;
        var source = RigResources.Get<RigAnimator>(file.Document, controller);
        var copy = RigResources.Get<RigAnimator>(document, assets[controller]);
        Assert.NotEqual(controller, copy.Id);
        Assert.Equal(assets[rig], copy.RigId);
        Assert.Equal(source.Layers[0].Id, copy.Layers[0].Id);
        Assert.Equal(source.Layers[0].InitialState, copy.Layers[0].InitialState);
        Assert.Equal(source.Layers[0].Transitions, copy.Layers[0].Transitions);
        Assert.Equal([assets[action], assets[legacy], assets[legacy]],
            copy.Layers.SelectMany(layer => layer.States).Select(state => state.AnimationId));
        Assert.Equal(assets[rig], RigResources.Get<RigAnimation>(document, assets[legacy]).RigId);
        Assert.Equal(assets[rig], RigResources.Get<RigAnimation>(document, assets[action]).RigId);
        var raw = JsonNode.Parse(document.Resources.Single(item => item.Id == copy.Id).Source)!;
        Assert.Equal("Motion", raw["Icon"]!.GetValue<string>());
        Assert.Equal(action.ToString(), raw["FutureField"]!.GetValue<string>());
        Assert.Equal(RigAnimator.TYPE_ID, raw["TypeId"]!.GetValue<string>());
        var partial = new ProjectSelectionCopy(file.Document, new Dictionary<Guid, Guid> { [controller] = copy.Id });
        var resource = file.Document.Resources.Single(item => item.Id == controller);
        var duplicate = resource with { Id = copy.Id, Source = partial.ResourceSource(resource) };
        Assert.Equal(RigResources.Dependencies(resource), RigResources.Dependencies(duplicate));
    }

    [Fact]
    public void LegacyPackageCanReuseActionsButCannotReplaceActionsWithControllers()
    {
        var source = Create();
        var path = Path.Combine(root.FullName, "old.nvpackage");
        var manifest = AssetPackage.Export(source, [legacy], path);
        using (var archive = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            archive.GetEntry("package.json")!.Delete();
            using var output = archive.CreateEntry("package.json").Open();
            JsonSerializer.Serialize(output, manifest with
            {
                Files = manifest.Files.Select(item => item.Id == legacy ? item with { Kind = "Resource" } : item).ToArray()
            });
        }
        var review = AssetPackage.Open(path).Review(source);
        Assert.Equal(AssetImportAction.Reuse, review.Items.Single(item => item.Id == legacy).Suggested);

        var standalone = Path.Combine(root.FullName, "controller.nvpackage");
        AssetPackage.Export(source, [controller], standalone, includeDependencies: false);
        var package = AssetPackage.Open(standalone);
        var required = package.Manifest.External.Single(item => item.Id == action);
        Assert.True(required.Accepts(source.Document, legacy));
        Assert.False(required.Accepts(source.Document, controller));
        Assert.Throws<InvalidDataException>(() => package.Review(source)
            .WithReplacements(new Dictionary<Guid, Guid> { [action] = controller }));
    }

    [Fact]
    public async Task MaskAndNestedMotionsRetainLocalKeysWhenTransferredOrRestored()
    {
        var bone = new RigBone(Guid.NewGuid(), "Arm", new(2, 2), 8);
        var skeleton = new RigAsset(rig, 32, 32) { Bones = [bone] };
        var animation = new RigAnimation(action, rig, 2, [new(RigChannels.Rotation(bone.Id), [new(0, 15)])]);
        var mask = new RigMask(Guid.NewGuid(), rig) { Bones = new() { [bone.Id] = .75 } };
        var weight = new RigParameter(Guid.NewGuid(), "Weight", RigParameterKind.Float, 1);
        var state = new RigState(Guid.NewGuid(), "Mix", Guid.Empty)
        {
            BlendTree = new(RigBlendMode.Direct, [new(action) { ParameterId = weight.Id }])
        };
        var sub = new RigState(Guid.NewGuid(), "Group", Guid.Empty) { SubMachine = new(state.Id, [state], []) };
        var animator = new RigAnimator(controller, rig, 2,
            [new(Guid.NewGuid(), "Base", sub.Id, [sub], []) { MaskId = mask.Id }]) { Parameters = [weight] };
        var clip = new Clip(Guid.NewGuid(), "Actor", ClipKind.Rig, 0, 1)
        {
            Rig = new(rig)
            {
                AnimationId = controller,
                Parameters = [new(weight.Id, RigParameterSource.Blackboard) { SourceId = Guid.NewGuid() }]
            }
        };
        var variable = new TimelineVariable(clip.Rig.Parameters[0].SourceId, "Mix", BlackboardKind.Number, new() { Value = 1 });
        var document = ProjectDocument.CreateDefault("Layers") with
        {
            Sequence = new()
            {
                Tracks = [new(Guid.NewGuid(), "Body", TrackKind.Standard) { Clips = [clip] }],
                Blackboard = new() { Variables = [variable] }
            },
            Resources =
            [
                new(rig, "Assets/arm.nvrig", JsonSerializer.Serialize(skeleton)),
                new(action, "Assets/play.nvanim", RigResources.Write(animation)),
                new(mask.Id, "Assets/arm.nvasset", RigResources.Write(mask)),
                new(controller, "Assets/layers.nvcontroller", RigResources.Write(animator))
            ]
        };
        var file = ProjectStore.Open(ProjectCreationService.Create(root.FullName, document).Path);
        var database = AssetDatabase.Open(file);
        Assert.Equal(mask.Id, Assert.Single(database.FindAssets<RigMask>()));
        Assert.Equal(mask.Id, Assert.Single(database.FindAssets("t:RigMask")));
        Assert.Equal(.75, database.LoadAsset<RigMask>(mask.Id)!.Bones[bone.Id]);
        Assert.Contains(controller, database.GetReferences(mask.Id));
        Assert.Contains(action, database.GetDependencies(controller, false));
        var variant = await CompositionVariants.CreateAsync(file, file.Document.TimelineId, "Local");
        var instance = variant.Sequence.Tracks.Single().Clips.Single().Rig!;
        var local = Assert.Single(variant.Sequence.Blackboard.Variables);
        Assert.NotEqual(variable.Id, local.Id);
        Assert.Equal(local.Id, Assert.Single(instance.Parameters).SourceId);
        Assert.Equal(weight.Id, instance.Parameters[0].ParameterId);
        Assert.Empty(AssetCatalog.BindingIssues(variant));
        var missing = variant with { Sequence = variant.Sequence with { Blackboard = new() } };
        Assert.Contains(local.Id.ToString(), Assert.Single(AssetCatalog.BindingIssues(missing)));
        var versions = new ProjectVersions(file);
        using var frozen = await versions.FreezeAsync();
        Assert.Contains(frozen.File.Document.Resources, r => r.Id == mask.Id);
        Assert.Contains(frozen.File.Document.Resources, r => r.Id == action);
        var path = Path.Combine(root.FullName, "tree.nvpackage");
        var manifest = AssetPackage.Export(file, [controller], path);
        Assert.Contains(manifest.Files, item => item.Id == mask.Id);
        var target = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Copy"));
        var review = AssetPackage.Open(path).Review(target);
        using var plan = review.Prepare(review.Items.ToDictionary(item => item.Id, _ => AssetImportAction.Copy));
        var ids = plan.ImportedAssets;
        var copy = ProjectStore.Open(plan.Commit().Path).Document;
        var copiedLayer = RigResources.Get<RigAnimator>(copy, ids[controller]).Layers.Single();
        Assert.Equal(ids[mask.Id], copiedLayer.MaskId);
        var copiedMask = RigResources.Get<RigMask>(copy, ids[mask.Id]);
        Assert.Equal(ids[rig], copiedMask.RigId);
        Assert.Equal(.75, copiedMask.Bones[bone.Id]);
        var child = copiedLayer.States.Single().SubMachine!.States.Single().BlendTree!.Children.Single();
        Assert.Equal(ids[action], child.AnimationId);
        Assert.Equal(weight.Id, child.ParameterId);
    }

    public void Dispose() => root.Delete(true);
}
