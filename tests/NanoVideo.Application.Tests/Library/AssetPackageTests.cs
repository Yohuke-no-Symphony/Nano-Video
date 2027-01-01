using System.IO.Compression;
using System.Text.Json;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Tests.Library;

public sealed class AssetPackageTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-asset-package-");
    private readonly Guid entryId = Guid.NewGuid();
    private readonly Guid music = Guid.NewGuid();
    private readonly Guid texture = Guid.NewGuid();
    private readonly Guid port = Guid.NewGuid();

    private string Archive => Path.Combine(root.FullName, "Pulse.nvpackage");
    private static CancellationToken Token => CancellationToken.None;

    [Fact]
    public void ImportedScriptReadsItsRelocatedDataAndLeavesUnrelatedStringsAlone()
    {
        var source = Source();
        var config = new ProjectResource(Guid.NewGuid(), "Assets/Shared/palette.json");
        File.WriteAllText(Path.Combine(source.DirectoryPath, config.Path), "[2,3]");
        var script = source.Document.Scripts.Single(item => item.Label == "Pulse") with
        {
            Source = """
                public sealed class Pulse
                {
                    public string Label => "Assets/Shared/palette.json";
                    public string Evaluate(NanoVideo.Core.Frames.FrameContext frame) =>
                        frame.AssetDatabase.ReadAllText("Assets/Shared/palette.json");
                }
                """
        };
        var document = ScriptAssets.Update(source.Document, script);
        document = document with { Resources = [.. document.Resources, config] };
        var manifest = AssetPackage.Export(source with { Document = document }, [entryId], Archive, token: Token);
        Assert.Contains(manifest.Files, file => file.Kind == "TextAsset" && file.Id == config.Id);
        Directory.Delete(source.DirectoryPath, true);

        var target = Target();
        Directory.CreateDirectory(Path.Combine(target.DirectoryPath, "Assets", "Shared"));
        var review = AssetPackage.Open(Archive, Token).Review(target, Token);
        using var plan = review.Prepare(Choices(review), Token);
        var imported = ProjectStore.Open(plan.Commit().Path);
        var copy = imported.Document.Resources.Single(item => item.Extension == ".json");
        Assert.NotEqual(config.Path, copy.Path);
        var code = imported.Document.Scripts.Single(item => item.Source.Contains("ReadAllText")).Source;
        Assert.Contains($"ReadAllText(\"{copy.Path}\")", code);
        Assert.Contains($"Label => \"{config.Path}\"", code);
        Assert.Equal("[2,3]", AssetDatabase.Open(imported).ReadAllText(copy.Id));
    }

    [Fact]
    public void CopyWithoutSourceProjectRebindsTheWholeGraphAndIsolatesSameNameCode()
    {
        var source = Source();
        var manifest = AssetPackage.Export(source, [entryId], Archive, token: Token);
        Assert.Contains(manifest.Files, item => item.Kind == "Material");
        Assert.Contains(manifest.Files, item => item.Kind == "Image");
        Assert.DoesNotContain(manifest.Files, file => file.Path.Contains("Unrelated") || file.Path.EndsWith(".wav"));
        Assert.DoesNotContain(root.FullName, JsonSerializer.Serialize(manifest));
        Directory.Delete(source.DirectoryPath, true);
        var target = Target();
        var review = AssetPackage.Open(Archive, Token).Review(target, token: Token);
        Assert.Equal("Assets/Pulse 2.nvgraph", review.Items.Single(item => item.Id == entryId).TargetPath);
        using var plan = review.Prepare(Choices(review, copy: true), Token);
        var imported = plan.Commit();
        File.Delete(Archive);
        var reopened = ProjectStore.Open(imported.Path);
        var document = reopened.Document;
        var graph = Assert.Single(document.Graphs, graph => graph.Id == plan.ImportedAssets[entryId]);
        Assert.NotEqual(entryId, graph.Id);
        Assert.Equal("Pulse 2", graph.Name);
        var definition = Assert.IsType<LayerEffectDefinition>(graph.Definition);
        Assert.Equal(music, Assert.Single(definition.Ports).Id);
        var component = Assert.Single(definition.Components);
        Assert.Equal(music, component.Music["step"].ControllerId);
        Assert.Equal(music, definition.Drivers["Opacity"].Single().ControllerId);
        var script = document.Scripts.Single(item => item.Id == component.ScriptId);
        Assert.StartsWith("namespace Copy", script.Source);
        Assert.Contains(document.Scripts, item => item.Source.Contains("class Helper") && item.Source.Contains("Strength = 5"));
        Assert.Equal(target.Document.Scripts[0].Source, document.Scripts.Single(item => item.Id == target.Document.Scripts[0].Id).Source);
        var child = document.Graphs.Single(item => item.Id == definition.Effects[0].GraphId);
        Assert.Equal(port, child.Graph.Nodes.Single().Id);
        Assert.Equal(12, definition.Effects[0].Parameters[port.ToString("N")]);
        Assert.Equal(port.ToString("N"), Assert.Single(definition.Effects[0].Curves).Property);
        var materialId = definition.Effects[1].Material!.MaterialId;
        var material = JsonSerializer.Deserialize<MaterialAsset>(document.Resources.Single(item => item.Id == materialId).Source)!;
        Assert.Equal(materialId, material.Id);
        Assert.Equal(2, material.Passes.Length);
        foreach (var pass in material.Passes)
        {
            var shader = document.Scripts.Single(item => item.Id == pass.ShaderId);
            Assert.Contains("float tint", ShaderIncludes.Expand(document.Resources, shader.Path!, shader.Source));
        }
        var image = document.Assets.Single(asset => asset.Id == material.Textures["mask"]);
        Assert.NotEqual(texture, image.Id);
        Assert.Equal(image.Id, definition.Effects[1].Material!.Textures["mask"]);
        Assert.Equal(new byte[] { 2, 4, 6 }, File.ReadAllBytes(AssetCatalog.Resolve(reopened, image)));
        Assert.False(TimelineFiles.HasExternalChanges(reopened));
    }

    [Fact]
    public void ReimportReusesIdenticalIdsAndUpdatesOnlyTheChangedAssetInPlace()
    {
        var source = Source();
        AssetPackage.Export(source, [entryId], Archive);
        var first = AssetPackage.Open(Archive).Review(ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Blank")));
        using var import = first.Prepare(Choices(first));
        var target = ProjectStore.Open(import.Commit().Path);
        var graph = target.Document.Graphs.Single(item => item.Id == entryId);
        var review = AssetPackage.Open(Archive).Review(target);
        Assert.All(review.Items, item => Assert.Equal(AssetImportAction.Reuse, item.Suggested));
        var controller = Guid.NewGuid();
        var attached = new EffectInstance(Guid.NewGuid(), graph.Id).Bind(music.ToString("N"), controller);
        var sequence = new TimelineSequence
        {
            Tracks = [new(Guid.NewGuid(), "Layer", TrackKind.Standard) { Effects = [attached] }]
        };
        target = ProjectStore.Persist(target with { Document = target.Document with { Sequence = sequence } });
        var path = AssetCatalog.Resolve(source, source.Document.Assets.Single());
        File.WriteAllBytes(path, [8, 9, 10]);
        AssetPackage.Export(source, [entryId], Archive, overwrite: true);
        var update = AssetPackage.Open(Archive).Review(target);
        Assert.Equal(texture, Assert.Single(update.Items, item => item.Suggested == AssetImportAction.Update).Id);
        var existing = AssetCatalog.Resolve(target, target.Document.Assets.Single());
        using var next = update.Prepare(Choices(update));
        Assert.Equal(existing, Assert.Single(next.ReplacedAssets));
        var result = ProjectStore.Open(next.Commit(afterPublish: _ =>
            Assert.Equal(new byte[] { 2, 4, 6 }, File.ReadAllBytes(next.GetBackupPath(existing)!))).Path);
        Assert.Equal(new byte[] { 8, 9, 10 }, File.ReadAllBytes(existing));
        Assert.Equal(controller, Assert.Single(ProjectReferences.Effects(result.Document.Sequence)).Bindings[music.ToString("N")]);
        Assert.Equal(texture, result.Document.Assets.Single().Id);
        Assert.Equal(graph.Path, result.Document.Graphs.Single(item => item.Id == entryId).Path);
        var changed = source.Document.Graphs.Select(item => item.Id != entryId ? item :
            item with { Definition = item.Definition! with { Ports = [] } }).ToArray();
        AssetPackage.Export(source with { Document = source.Document with { Graphs = changed } }, [entryId], Archive, overwrite: true);
        var incompatible = AssetPackage.Open(Archive).Review(result);
        Assert.DoesNotContain(AssetImportAction.Update, incompatible.Items.Single(item => item.Id == entryId).Actions);
    }

    [Fact]
    public void FailureAndCancellationLeaveTheProjectUntouched()
    {
        AssetPackage.Export(Source(), [entryId], Archive, token: Token);
        var target = Target();
        var review = AssetPackage.Open(Archive, Token).Review(target, token: Token);
        var before = Directory.GetFileSystemEntries(target.DirectoryPath, "*", SearchOption.AllDirectories).Order().ToArray();
        using (var plan = review.Prepare(Choices(review), Token))
        {
            Assert.Throws<IOException>(() => plan.Commit(path =>
            {
                if (path == target.Path)
                {
                    throw new IOException("before manifest");
                }
            }));
        }
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
        using (var plan = review.Prepare(Choices(review), cancel.Token))
        {
            cancel.Cancel();
            Assert.ThrowsAny<OperationCanceledException>(() => plan.Commit());
        }
        Assert.Equal(before, Directory.GetFileSystemEntries(target.DirectoryPath, "*", SearchOption.AllDirectories).Order());
        Assert.False(TimelineFiles.HasExternalChanges(target));
    }

    [Fact]
    public void OnlyTheAssetPackageExtensionCanBeOpenedOrWritten()
    {
        var source = Source();
        var old = Path.ChangeExtension(Archive, ".nveffect");
        Assert.Throws<InvalidDataException>(() => AssetPackage.Export(source, [entryId], old, token: Token));
        Assert.False(File.Exists(old));
        AssetPackage.Export(source, [entryId], Archive, token: Token);
        File.Move(Archive, old);
        Assert.Throws<InvalidDataException>(() => AssetPackage.Open(old, Token));
    }

    [Theory]
    [InlineData("outside")]
    [InlineData("version")]
    [InlineData("digest")]
    [InlineData("duplicate")]
    public void InvalidManifestsAreRejectedBeforeWritingToAnyProject(string problem)
    {
        var manifest = AssetPackage.Export(Source(), [entryId], Archive, token: Token);
        using (var archive = ZipFile.Open(Archive, ZipArchiveMode.Update))
        {
            archive.GetEntry("package.json")!.Delete();
            var updated = problem switch
            {
                "outside" => manifest with
                {
                    Files = [manifest.Files[0] with { Path = "Assets/../../escaped.nvgraph" }, .. manifest.Files.Skip(1)]
                },
                "version" => manifest with { Version = 999 },
                "digest" => manifest with { Files = [manifest.Files[0] with { Digest = "wrong" }, .. manifest.Files.Skip(1)] },
                _ => manifest with { Files = [manifest.Files[0], manifest.Files[0], .. manifest.Files.Skip(2)] }
            };
            using var stream = archive.CreateEntry("package.json").Open();
            JsonSerializer.Serialize(stream, updated);
        }
        Assert.Throws<InvalidDataException>(() => AssetPackage.Open(Archive, Token));
        Assert.False(File.Exists(Path.Combine(root.FullName, "escaped.nvgraph")));
    }

    [Fact]
    public void ASecondValidArchiveCannotReplaceCodeBetweenReviewAndAcceptance()
    {
        var source = Source();
        AssetPackage.Export(source, [entryId], Archive, token: Token);
        var target = Target();
        var review = AssetPackage.Open(Archive, Token).Review(target, token: Token);
        var scripts = source.Document.Scripts.Select(script => script.Label == "Helper"
            ? script with { Source = script.Source.Replace("Strength = 5", "Strength = 1") } : script).ToArray();
        AssetPackage.Export(source with { Document = source.Document with { Scripts = scripts } }, [entryId], Archive,
            overwrite: true, token: Token);
        Assert.Throws<InvalidDataException>(() => review.Prepare(Choices(review), Token));
        Assert.False(TimelineFiles.HasExternalChanges(target));
    }

    [Fact]
    public void ExplicitSelectionRequiresMissingReferencesOrExistingTargetAssets()
    {
        var source = Source();
        var target = Target();
        var manifest = AssetPackage.Export(source, [entryId], Archive, includeDependencies: false);
        Assert.Single(manifest.Files);
        Assert.NotEmpty(manifest.External);
        var review = AssetPackage.Open(Archive).Review(target);
        Assert.NotEmpty(review.MissingDependencies(Choices(review)));
        Assert.Throws<InvalidDataException>(() => review.Prepare(Choices(review)));
        var full = AssetPackage.Export(source, [entryId], Archive, overwrite: true);
        Assert.Empty(full.External);
        review = AssetPackage.Open(Archive).Review(target);
        var partial = Choices(review);
        partial[texture] = AssetImportAction.Skip;
        Assert.Contains(texture, review.MissingDependencies(partial));
        Assert.Throws<InvalidDataException>(() => review.Prepare(partial));
        partial[texture] = AssetImportAction.Import;
        partial[entryId] = AssetImportAction.Skip;
        using var dependencies = review.Prepare(partial);
        var installed = dependencies.Commit();
        Assert.DoesNotContain(installed.Document.Graphs, graph => graph.Id == entryId);
        AssetPackage.Export(source, [entryId], Archive, includeDependencies: false, overwrite: true);
        var ready = AssetPackage.Open(Archive).Review(installed);
        Assert.Empty(ready.MissingDependencies(Choices(ready)));
        using var selected = ready.Prepare(Choices(ready));
        var reopened = ProjectStore.Open(selected.Commit().Path);
        Assert.Contains(reopened.Document.Graphs, graph => graph.Id == entryId);
    }

    [Fact]
    public void SkippingANestedGraphWithMissingInputPortsBlocksImportOfItsConsumers()
    {
        var source = Source();
        var nested = source.Document.Graphs.Single(item => item.Id != entryId);
        var target = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Blank") with
        {
            Graphs = [nested with { Graph = new([], []) }]
        });
        AssetPackage.Export(source, [entryId], Archive);
        var review = AssetPackage.Open(Archive).Review(target);
        var actions = Choices(review);
        Assert.Equal(AssetImportAction.Update, actions[nested.Id]);
        Assert.Empty(review.MissingDependencies(actions));
        actions[nested.Id] = AssetImportAction.Skip;
        Assert.Contains(nested.Id, review.MissingDependencies(actions));
        Assert.Throws<InvalidDataException>(() => review.Prepare(actions));
        AssetPackage.Export(source, [entryId], Archive, includeDependencies: false, overwrite: true);
        var external = AssetPackage.Open(Archive).Review(target);
        Assert.Contains(nested.Id, external.MissingDependencies(Choices(external)));
        Assert.Throws<InvalidDataException>(() => external.WithReplacements(new Dictionary<Guid, Guid>
        {
            [nested.Id] = nested.Id
        }));
    }

    [Fact]
    public void ReplacingAnExternalNestedGraphSwitchesOnlyTheFileReference()
    {
        var source = Source();
        var child = source.Document.Graphs.Single(item => item.Id != entryId);
        var replacement = child with { Id = Guid.NewGuid(), Name = "Replacement", Path = "Assets/Replacement.nvgraph" };
        var target = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Blank") with
        {
            Graphs = [replacement]
        });
        AssetPackage.Export(source, [entryId], Archive);
        var initial = AssetPackage.Open(Archive).Review(target);
        var choices = Choices(initial);
        choices[child.Id] = AssetImportAction.Skip;
        choices[entryId] = AssetImportAction.Skip;
        using var prerequisites = initial.Prepare(choices);
        target = ProjectStore.Open(prerequisites.Commit().Path);
        AssetPackage.Export(source, [entryId], Archive, includeDependencies: false, overwrite: true);
        var review = AssetPackage.Open(Archive).Review(target).WithReplacements(new Dictionary<Guid, Guid>
        {
            [child.Id] = replacement.Id
        });
        using var plan = review.Prepare(Choices(review));
        var result = ProjectStore.Open(plan.Commit().Path);
        var imported = result.Document.Graphs.Single(item => item.Id == entryId);
        Assert.Equal(replacement.Id, imported.Definition!.Effects[0].GraphId);
        Assert.Equal(12, imported.Definition.Effects[0].Parameters[port.ToString("N")]);
    }

    private static Dictionary<Guid, AssetImportAction> Choices(AssetImportReview review, bool copy = false) =>
        review.Items.ToDictionary(item => item.Id, item => copy ? AssetImportAction.Copy : item.Suggested);

    [Fact]
    public void IndependentTimelineCopiesRemapEmbeddedGraphInputsAndLeaveLocalIdsStable()
    {
        var source = Source();
        var attached = new EffectInstance(Guid.NewGuid(), entryId);
        var sequence = new TimelineSequence
        {
            Tracks = [new(Guid.NewGuid(), "Layer", TrackKind.Standard) { Effects = [attached] }]
        };
        var before = source.Document with { Sequence = sequence };
        var duplicate = TimelineFiles.Create(before, "Duplicate", before.TimelineId);
        var instance = Assert.Single(ProjectReferences.Effects(duplicate.Sequence));
        Assert.NotEqual(entryId, instance.GraphId);
        var definition = duplicate.Graphs.Single(graph => graph.Id == instance.GraphId).Definition!;
        var original = before.Graphs.Single(graph => graph.Id == entryId).Definition!;
        Assert.Equal(original.OwnerId, definition.OwnerId);
        Assert.Equal(original.Components.Single().Id, definition.Components.Single().Id);
        Assert.NotEqual(original.Components.Single().ScriptId, definition.Components.Single().ScriptId);
        var child = definition.Effects[0];
        Assert.NotEqual(original.Effects[0].GraphId, child.GraphId);
        var input = duplicate.Graphs.Single(graph => graph.Id == child.GraphId).Graph.Nodes.Single();
        Assert.NotEqual(port, input.Id);
        Assert.Equal(12, child.Parameters[input.Id.ToString("N")]);
        Assert.Equal(input.Id.ToString("N"), child.Curves.Single().Property);
        Assert.Equal(music, definition.Drivers["Opacity"].Single().ControllerId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CorruptOrMissingFilesCannotBeWrittenEvenWhenChangedAfterReview(bool deleted)
    {
        AssetPackage.Export(Source(), [entryId], Archive, token: Token);
        var target = Target();
        var review = AssetPackage.Open(Archive, Token).Review(target, token: Token);
        using (var archive = ZipFile.Open(Archive, ZipArchiveMode.Update))
        {
            var entry = archive.Entries.Single(entry => entry.Name.EndsWith(".png"));
            if (deleted)
            {
                entry.Delete();
            }
            else
            {
                using var stream = entry.Open();
                stream.WriteByte(99);
            }
        }
        Assert.Throws<InvalidDataException>(() => AssetPackage.Open(Archive, Token));
        Assert.Throws<InvalidDataException>(() => review.Prepare(Choices(review), Token));
        Assert.False(TimelineFiles.HasExternalChanges(target));
        Assert.Empty(Directory.GetDirectories(target.DirectoryPath, ".nv-write-*"));
    }

    private ProjectFile Target()
    {
        var script = new ScriptAsset(Guid.NewGuid(), "Code", "Pulse", "public sealed class Pulse { }", [])
        {
            Path = "Assets/Pulse.cs", TypeName = "Pulse"
        };
        return ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Target") with
        {
            Scripts = [script], Graphs = [new(Guid.NewGuid(), "Pulse", new([], [])) { Kind = GraphKind.Filter }]
        });
    }

    private ProjectFile Source()
    {
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Source"));
        var path = Path.Combine(file.DirectoryPath, "Assets", "Glow.png");
        File.WriteAllBytes(path, [2, 4, 6]);
        var image = new ProjectAsset(texture, AssetKind.Image, "Assets/Glow.png");
        var script = new ScriptAsset(Guid.NewGuid(), "Code", "Pulse", "public sealed class Pulse { public int Evaluate() => Helper.Strength; }", [])
        {
            Path = "Assets/Pulse.cs", TypeName = "Pulse"
        };
        var helper = new ScriptAsset(Guid.NewGuid(), "Code", "Helper", "internal static class Helper { public const int Strength = 5; }", [])
        {
            Path = "Assets/Helper.cs", TypeName = "Helper"
        };
        var shader = new ScriptAsset(Guid.NewGuid(), "Shader", "Pass", "#include \"../Shared/Color.hlsli\"\n", [])
        {
            Path = "Assets/Passes/Pass.hlsl"
        };
        var second = shader with { Id = Guid.NewGuid(), Label = "Second", Path = "Assets/Passes/Second.hlsl" };
        var material = new MaterialAsset(Guid.NewGuid(), shader.Id)
        {
            Textures = new() { ["mask"] = texture }, Passes = [new(shader.Id), new(second.Id)]
        };
        var component = new ScriptComponent(Guid.NewGuid(), script.Id)
        {
            Music = new() { ["step"] = new(Guid.NewGuid(), DriverOperation.Add) { ControllerId = music } }
        };
        var input = new VisualNode(port, "GraphInput", "Gain", 0, 0) { Ports = [new("value", "Gain", "Number", true)] };
        var child = new GraphAsset(Guid.NewGuid(), "Nested", new([input], [])) { Kind = GraphKind.Filter };
        var owner = Guid.NewGuid();
        var output = new VisualNode(Guid.NewGuid(), "GraphOutput", "Output", 180, 0);
        var entry = new GraphAsset(entryId, "Pulse", new([output], []))
        {
            Kind = GraphKind.Filter,
            Definition = new(owner)
            {
                Components = [component],
                Ports = [new(music, "Music", LayerEffectPortKind.Music, new(owner, "Opacity"))],
                Effects =
                [
                    new(Guid.NewGuid(), child.Id)
                    {
                        Parameters = new() { [port.ToString("N")] = 12 },
                        Curves = [new(port.ToString("N"), [new(0, 1)])]
                    },
                    new(Guid.NewGuid(), Guid.Empty) { Material = new(material.Id) { Textures = new() { ["mask"] = texture } } }
                ],
                Drivers = new() { ["Opacity"] = [new(Guid.NewGuid(), DriverOperation.Add) { ControllerId = music }] }
            }
        };
        return ProjectStore.Persist(file with
        {
            Document = file.Document with
            {
                Graphs = [entry, child], Assets = [image],
                Scripts = [script, helper, shader, second, helper with
                {
                    Id = Guid.NewGuid(), TypeName = "Unrelated", Label = "Unrelated", Path = "Assets/Unrelated.cs",
                    Source = "public sealed class Unrelated { }"
                }],
                Resources = [new(material.Id, "Assets/Glow.nvmat", JsonSerializer.Serialize(material)),
                    new(Guid.NewGuid(), "Assets/Shared/Color.hlsli", "float tint;")]
            }
        });
    }

    public void Dispose() => root.Delete(true);
}
