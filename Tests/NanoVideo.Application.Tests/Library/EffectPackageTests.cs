using System.IO.Compression;
using System.Text.Json;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Tests.Library;

public sealed class EffectPackageTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-effect-package-");
    private readonly Guid entryId = Guid.NewGuid();
    private readonly Guid music = Guid.NewGuid();
    private readonly Guid texture = Guid.NewGuid();
    private readonly Guid port = Guid.NewGuid();

    private string Archive => Path.Combine(root.FullName, "Pulse.nveffect");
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
        var manifest = EffectPackage.Export(source with { Document = document }, entryId, Archive, token: Token);
        Assert.Contains(manifest.Files, file => file.Kind == "Data" && file.Id == config.Id);
        Directory.Delete(source.DirectoryPath, true);

        using var plan = EffectPackage.Open(Archive, Token).Review(Target(), token: Token).Prepare(false, false, Token);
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
        var manifest = EffectPackage.Export(source, entryId, Archive, token: Token);
        Assert.Contains("multi-pass", manifest.Capabilities);
        Assert.Contains(manifest.Inputs, input => input.Id == music && input.RequiresBinding);
        Assert.DoesNotContain(manifest.Files, file => file.Path.Contains("Unrelated") || file.Path.EndsWith(".wav"));
        Assert.DoesNotContain(root.FullName, JsonSerializer.Serialize(manifest));
        Directory.Delete(source.DirectoryPath, true);
        var target = Target();
        var review = EffectPackage.Open(Archive, Token).Review(target, token: Token);
        Assert.Contains("Pulse", review.ClassConflicts);
        Assert.Contains("Pulse", review.NameConflicts);
        using var plan = review.Prepare(false, false, Token);
        var imported = plan.Commit();
        File.Delete(Archive);
        var reopened = ProjectStore.Open(imported.Path);
        var document = reopened.Document;
        var graph = Assert.Single(document.Graphs, graph => graph.PackageOriginId == entryId);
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
        Assert.False(image.Linked);
        Assert.Equal(image.Id, definition.Effects[1].Material!.Textures["mask"]);
        Assert.Equal(new byte[] { 2, 4, 6 }, File.ReadAllBytes(AssetCatalog.Resolve(reopened, image)));
        Assert.False(TimelineFiles.HasExternalChanges(reopened));
    }

    [Fact]
    public void UpdatingKeepsRootAndBindingAndCanReuseIdenticalMaterialAndTexture()
    {
        var source = Source();
        EffectPackage.Export(source, entryId, Archive, token: Token);
        var package = EffectPackage.Open(Archive, Token);
        using var first = package.Review(Target(), token: Token).Prepare(false, false, Token);
        var imported = first.Commit();
        var graph = imported.Document.Graphs.Single(graph => graph.PackageOriginId == entryId);
        var controller = Guid.NewGuid();
        var attached = new EffectInstance(Guid.NewGuid(), graph.Id).Bind(music.ToString("N"), controller);
        var sequence = new TimelineSequence
        {
            Tracks = [new(Guid.NewGuid(), "Layer", TrackKind.Standard) { Effects = [attached] }]
        };
        var target = ProjectStore.Persist(imported with { Document = imported.Document with { Sequence = sequence } });
        var review = package.Review(target, token: Token);
        Assert.True(review.CanUpdate);
        Assert.Contains(texture, review.Reusable.Keys);
        Assert.All(source.Document.Scripts.Where(script => script.Label is "Helper" or "Pulse"),
            script => Assert.Contains(script.Id, review.Reusable.Keys));
        Assert.Contains(source.Document.Resources.Single(item => item.Extension == ".nvmat").Id, review.Reusable.Keys);
        using var next = review.Prepare(true, true, Token);
        var result = ProjectStore.Open(next.Commit().Path);
        var updated = Assert.Single(result.Document.Graphs, item => item.PackageOriginId == entryId);
        Assert.Equal(graph.Id, updated.Id);
        Assert.Equal(graph.Path, updated.Path);
        Assert.Equal(controller, Assert.Single(ProjectReferences.Effects(result.Document.Sequence)).Bindings[music.ToString("N")]);
        Assert.Equal(target.Document.Assets.Length, result.Document.Assets.Length);
        Assert.Equal(target.Document.Scripts.Length, result.Document.Scripts.Length);
        var edited = source.Document.Graphs.Select(item => item.Id != entryId ? item :
            item with { Definition = item.Definition! with { Ports = [] } }).ToArray();
        EffectPackage.Export(source with { Document = source.Document with { Graphs = edited } }, entryId, Archive,
            overwrite: true, token: Token);
        var incompatible = EffectPackage.Open(Archive, Token).Review(result, token: Token);
        Assert.False(incompatible.CanUpdate);
        Assert.Contains("Music", incompatible.ChangedInputs);
        Assert.Throws<InvalidDataException>(() => incompatible.Prepare(true, true, Token));
        using var copy = incompatible.Prepare(false, false, Token);
        Assert.Equal(2, copy.Result.Document.Graphs.Count(item => item.PackageOriginId == entryId));
    }

    [Fact]
    public void FailureAndCancellationLeaveTheProjectUntouched()
    {
        EffectPackage.Export(Source(), entryId, Archive, token: Token);
        var target = Target();
        var review = EffectPackage.Open(Archive, Token).Review(target, token: Token);
        var before = Directory.GetFileSystemEntries(target.DirectoryPath, "*", SearchOption.AllDirectories).Order().ToArray();
        using (var plan = review.Prepare(false, false, Token))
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
        using (var plan = review.Prepare(false, false, cancel.Token))
        {
            cancel.Cancel();
            Assert.ThrowsAny<OperationCanceledException>(() => plan.Commit());
        }
        Assert.Equal(before, Directory.GetFileSystemEntries(target.DirectoryPath, "*", SearchOption.AllDirectories).Order());
        Assert.False(TimelineFiles.HasExternalChanges(target));
    }

    [Theory]
    [InlineData("outside")]
    [InlineData("version")]
    [InlineData("capability")]
    [InlineData("duplicate")]
    public void InvalidManifestsAreRejectedBeforeWritingToAnyProject(string problem)
    {
        var manifest = EffectPackage.Export(Source(), entryId, Archive, token: Token);
        using (var archive = ZipFile.Open(Archive, ZipArchiveMode.Update))
        {
            archive.GetEntry("effect.json")!.Delete();
            var updated = problem switch
            {
                "outside" => manifest with
                {
                    Files = [manifest.Files[0] with { Path = "Assets/../../escaped.nvgraph" }, .. manifest.Files.Skip(1)]
                },
                "version" => manifest with { Version = 999 },
                "capability" => manifest with { Capabilities = [.. manifest.Capabilities, "unknown-extension"] },
                _ => manifest with { Files = [manifest.Files[0], manifest.Files[0], .. manifest.Files.Skip(2)] }
            };
            using var stream = archive.CreateEntry("effect.json").Open();
            JsonSerializer.Serialize(stream, updated);
        }
        Assert.Throws<InvalidDataException>(() => EffectPackage.Open(Archive, Token));
        Assert.False(File.Exists(Path.Combine(root.FullName, "escaped.nvgraph")));
    }

    [Fact]
    public void ASecondValidArchiveCannotReplaceCodeBetweenReviewAndAcceptance()
    {
        var source = Source();
        EffectPackage.Export(source, entryId, Archive, token: Token);
        var target = Target();
        var review = EffectPackage.Open(Archive, Token).Review(target, token: Token);
        var scripts = source.Document.Scripts.Select(script => script.Label == "Helper"
            ? script with { Source = script.Source.Replace("Strength = 5", "Strength = 1") } : script).ToArray();
        EffectPackage.Export(source with { Document = source.Document with { Scripts = scripts } }, entryId, Archive,
            overwrite: true, token: Token);
        Assert.Throws<InvalidDataException>(() => review.Prepare(false, false, Token));
        Assert.False(TimelineFiles.HasExternalChanges(target));
    }

    [Fact]
    public void PublicImagesRequireOptInAndTheSourceMusicNeverLeavesItsProject()
    {
        var source = Source();
        var audio = new ProjectAsset(Guid.NewGuid(), AssetKind.Audio, Path.Combine(root.FullName, "Private.wav"), true);
        var entry = new GraphAsset(entryId, "Card", new(
        [
            new(Guid.NewGuid(), "GraphInput", "Music", 10, 10)
            {
                AssetId = audio.Id, Ports = [new("value", "Music", "Audio", true)]
            },
            new(Guid.NewGuid(), "GraphInput", "Picture", 10, 90)
            {
                AssetId = texture, Ports = [new("value", "Picture", "Layer", true)]
            }
        ], [])) { Kind = GraphKind.Filter };
        source = source with { Document = source.Document with
        {
            Graphs = [entry], Assets = [.. source.Document.Assets, audio], MasterId = audio.Id
        } };
        var plain = EffectPackage.Export(source, entryId, Archive, token: Token);
        Assert.Single(plain.Files);
        Assert.All(plain.Inputs, input => Assert.True(input.RequiresBinding));
        var copy = EffectPackage.Export(source, entryId, Archive, includeInputImages: true, overwrite: true, token: Token);
        Assert.Equal(2, copy.Files.Length);
        Assert.DoesNotContain(copy.Files, file => file.Id == audio.Id);
        using var imported = EffectPackage.Open(Archive, Token).Review(Target(), token: Token).Prepare(false, false, Token);
        var document = imported.Commit().Document;
        var graph = document.Graphs.Single(item => item.PackageOriginId == entryId);
        Assert.Null(graph.Graph.Nodes[0].AssetId);
        Assert.Equal(document.Assets.Single().Id, graph.Graph.Nodes[1].AssetId);
        Assert.Null(document.MasterId);
    }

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
        EffectPackage.Export(Source(), entryId, Archive, token: Token);
        var target = Target();
        var review = EffectPackage.Open(Archive, Token).Review(target, token: Token);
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
        Assert.Throws<InvalidDataException>(() => EffectPackage.Open(Archive, Token));
        Assert.Throws<InvalidDataException>(() => review.Prepare(true, false, Token));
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
        var path = Path.Combine(file.DirectoryPath, "Glow.png");
        File.WriteAllBytes(path, [2, 4, 6]);
        var image = new ProjectAsset(texture, AssetKind.Image, path, true);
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
