using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Projects;
using NanoVideo.Pipeline;
using NanoVideo.Scripting;

namespace NanoVideo.Export.Tests;

public sealed class ProjectImportTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory();

    [Fact]
    public async Task ImportedScoreLivesInProjectCacheAndRebuildsAfterClearingIt()
    {
        var file = Create();
        var assets = Path.Combine(file.DirectoryPath, "Assets");
        var source = Path.Combine(assets, "Example.mid");
        var original = Convert.FromHexString("4D546864000000060000000101E04D54726B0000000D00903C648360803C0000FF2F00");
        File.WriteAllBytes(source, original);
        file = AssetDatabase.Refresh(file);
        var parent = Assert.Single(file.Document.Assets);
        var first = await ProjectImports.PrepareAsync(file, null, false, default);
        Assert.Empty(first.Errors);
        file = ProjectStore.Persist(file with { Document = first.Apply(file.Document) });
        var child = Assert.Single(file.Document.Assets, item => item.Origin is not null);
        var cache = Path.Combine(file.DirectoryPath, "Caches");
        Assert.Empty(Directory.GetFiles(assets, ".nvimport-*"));
        Assert.Contains("Caches", Directory.GetDirectories(file.DirectoryPath).Select(Path.GetFileName));
        var output = AssetCatalog.Resolve(file, child);
        Assert.StartsWith(cache + Path.DirectorySeparatorChar, output);
        Assert.True(File.Exists(output));

        Directory.Delete(cache, recursive: true);
        var plan = ProjectOpenPlan.Read(file.Path);
        Assert.Empty(plan.Missing);
        var reopened = plan.Complete(true);
        var rebuilt = await ProjectImports.PrepareAsync(reopened, null, false, default);
        Assert.Empty(rebuilt.Errors);
        Assert.Equal(0, rebuilt.CacheHits);
        Assert.True(File.Exists(output));
        var reader = AssetDatabase.Open(reopened with { Document = rebuilt.Apply(reopened.Document) });
        Assert.Equal(child.Id, Assert.Single(reader.GetSubAssets(parent.Id)).Id);
        Assert.Equal(60, Assert.Single(reader.LoadAsset<EventScoreAsset>(child.Id)!.Notes).Pitch);
        Assert.Equal(original, File.ReadAllBytes(source));
        Assert.Empty(Directory.GetFiles(assets, ".nvimport-*"));
    }

    [Fact]
    public async Task MidiExposesReadableStableChildAndRecoversDamagedCache()
    {
        var file = Create();
        var source = Path.Combine(file.DirectoryPath, "Assets", "Example.mid");
        var original = Convert.FromHexString("4D546864000000060000000101E04D54726B0000000D00903C648360803C0000FF2F00");
        File.WriteAllBytes(source, original);
        File.WriteAllText(Path.ChangeExtension(source, ".json"), """{"tracks":[],"duration":8,"bars":4}""");
        file = AssetDatabase.Refresh(file);
        var parent = Assert.Single(file.Document.Assets) with { ImportSettings = new() { Transpose = 2 } };
        file = file with { Document = file.Document with { Assets = [parent] } };
        var first = await ProjectImports.PrepareAsync(file, null, false, CancellationToken.None);
        Assert.Empty(first.Errors);
        file = file with { Document = first.Apply(file.Document) };
        var reader = AssetDatabase.Open(file);
        var score = Assert.Single(reader.GetSubAssets(parent.Id));
        Assert.Equal(62, Assert.Single(reader.LoadAsset<EventScoreAsset>(score.Id)!.Notes).Pitch);
        Assert.Equal(AssetType.TextAsset, reader.GetAssetInfo("Assets/Example.json")!.Type);
        Assert.Contains("tracks", reader.LoadAssetAtPath<TextAsset>("Assets/Example.json")!.Text);
        ProjectStore.Save(file);
        var reopened = ProjectStore.Open(file.Path);
        Assert.Equal(2, reopened.Document.Assets.Single(a => a.Id == parent.Id).ImportSettings!.Transpose);
        var second = await ProjectImports.PrepareAsync(reopened, null, false, CancellationToken.None);
        Assert.Empty(second.Errors);
        Assert.Equal(1, second.CacheHits);
        File.WriteAllText(AssetDisk.Resolve(file.DirectoryPath, score.Path!), "broken");
        var third = await ProjectImports.PrepareAsync(reopened, null, false, CancellationToken.None);
        Assert.Empty(third.Errors);
        Assert.Equal(0, third.CacheHits);
        reader = AssetDatabase.Open(reopened with { Document = third.Apply(reopened.Document) });
        Assert.Equal(score.Id, Assert.Single(reader.GetSubAssets(parent.Id)).Id);
        Assert.Equal(62, Assert.Single(reader.LoadAssetAtPath<EventScoreAsset>(parent.Path)!.Notes).Pitch);
        Assert.Equal(original, File.ReadAllBytes(source));

        var archive = Path.Combine(root.FullName, "Notes.nvpackage");
        var manifest = AssetPackage.Export(reopened, [parent.Id], archive, token: CancellationToken.None);
        Assert.Contains(manifest.Files, entry => entry.Id == score.Id);
        var target = ProjectCreationService.Create(root.FullName, new("Target", 64, 64, new(30)));
        var review = AssetPackage.Open(archive, CancellationToken.None).Review(target, CancellationToken.None);
        using var plan = review.Prepare(review.Items.ToDictionary(i => i.Id, i => AssetImportAction.Import));
        var imported = AssetDatabase.Open(ProjectStore.Open(plan.Commit().Path));
        Assert.Equal(score.Id, Assert.Single(imported.GetSubAssets(parent.Id)).Id);
        Assert.Equal(62, Assert.Single(imported.LoadAsset<EventScoreAsset>(score.Id)!.Notes).Pitch);
        Assert.Equal(parent.Path, imported.GUIDToAssetPath(score.Id));
        Assert.Equal(score.Id, imported.GetReference<EventScoreAsset>(parent.Path).Id);
        Assert.True(imported.TryLoadAsset<EventScoreAsset>(parent.Path, out var byPath));
        Assert.Equal(62, Assert.Single(byPath.Notes).Pitch);
    }

    [Fact]
    public async Task ImportWorkerHonorsTrustSettingsAndDependencyChangesAndKeepsLastSuccessfulGeneration()
    {
        var file = Create();
        var folder = Path.Combine(file.DirectoryPath, "Assets");
        Directory.CreateDirectory(Path.Combine(folder, "Editor"));
        File.WriteAllText(Path.Combine(folder, "Editor", "Brush.cs"), """
            using NanoVideo.Core.Assets;
            using NanoVideo.Scripting;
            [ScriptedImporter(1, "brush", Id="brush")]
            public sealed class Brush : ScriptedImporter
            {
                [Input("prefix", "Prefix")] public string Prefix { get; set; } = "";
                public override void OnImportAsset(AssetImportContext context)
                {
                    context.DependsOnSourceAsset("Assets/palette.txt");
                    if (context.ReadAllText() == "broken")
                    {
                        context.LogImportError("rejected");
                        return;
                    }
                    var name = Prefix + context.AssetDatabase.ReadAllText("Assets/palette.txt");
                    context.AddObjectToAsset("main", new EventScoreAsset { TrackNames = [name] });
                    context.AddObjectToAsset("other", new EventScoreAsset());
                    context.SetMainObject("main");
                }
            }
            """);
        var palette = Path.Combine(folder, "palette.txt");
        var brush = Path.Combine(folder, "test.brush");
        File.WriteAllText(palette, "red");
        File.WriteAllText(brush, "ok");
        file = AssetDatabase.Refresh(file);
        var script = Assert.Single(file.Document.Scripts);
        var build = ProjectScripts.Compile([script]);
        Assert.True(build.Success, build.Message);
        var resource = file.Document.Resources.Single(r => r.Extension == ".brush") with
        {
            ImportProfile = new("brush", """{"prefix":"!"}""")
        };
        file = file with { Document = file.Document with
        {
            Resources = file.Document.Resources.Select(r => r.Id == resource.Id ? resource : r).ToArray()
        } };
        file = ProjectStore.Persist(file);
        var denied = await ProjectImports.PrepareAsync(file, build, false, CancellationToken.None);
        Assert.Empty(denied.Apply(file.Document).Assets);
        var first = await ProjectImports.PrepareAsync(file, build, true, CancellationToken.None);
        Assert.Empty(first.Errors);
        file = file with { Document = first.Apply(file.Document) };
        var reader = AssetDatabase.Open(file);
        var main = reader.GetMainAssetAtPath(resource.Path)!;
        Assert.Equal(2, reader.GetSubAssets(resource.Id).Length);
        Assert.Equal("!red", Assert.Single(reader.LoadAssetAtPath<EventScoreAsset>(resource.Path)!.TrackNames));
        var hit = await ProjectImports.PrepareAsync(file, build, true, CancellationToken.None);
        Assert.Equal(1, hit.CacheHits);
        File.WriteAllText(palette, "blue");
        file = AssetDatabase.Refresh(file);
        var update = await ProjectImports.PrepareAsync(file, build, true, CancellationToken.None);
        Assert.Empty(update.Errors);
        file = file with { Document = update.Apply(file.Document) };
        Assert.Equal("!blue", Assert.Single(AssetDatabase.Open(file).LoadAsset<EventScoreAsset>(main.Id)!.TrackNames));
        File.WriteAllText(brush, "broken");
        var failed = await ProjectImports.PrepareAsync(AssetDatabase.Refresh(file), build, true, CancellationToken.None);
        Assert.Contains("rejected", Assert.Single(failed.Errors));
        Assert.Same(file.Document, failed.Apply(file.Document));
    }

    private ProjectFile Create() => ProjectCreationService.Create(root.FullName, new("Imports", 64, 64, new(30)));

    public void Dispose() => root.Delete(true);
}
