using System.Text.Json;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Projects;
using NanoVideo.Pipeline;
using NanoVideo.Scripting;
using SkiaSharp;

namespace NanoVideo.Export.Tests;

public sealed class ScriptedAssetPackageTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-scripted-package-");
    private string Archive => Path.Combine(root.FullName, "Palette.nvpackage");

    private async Task<ProjectFile> SourceAsync()
    {
        var file = ProjectCreationService.Create(root.FullName, new("Source", 160, 90, new(30)));
        var dir = Path.Combine(file.DirectoryPath, "Assets");
        Directory.CreateDirectory(Path.Combine(dir, "Editor"));
        File.WriteAllText(Path.Combine(dir, "Palette.cs"), """
            using NanoVideo.Core.Assets;
            using NanoVideo.Scripting;

            [CreateAssetMenu("Sample/Palette", Id = "sample.palette")]
            public sealed class Palette : DataAsset
            {
                [Input("link", "Link")] public AssetRef<AssetInfo> Image { get; set; }
                [Input("nested", "Nested")] public AssetRef<AssetInfo>[] Nested { get; set; } = [];
                [Input("title", "Title")] public string Title { get; set; } = "";
            }
            """);
        File.WriteAllText(Path.Combine(dir, "Editor", "ReadPalette.cs"), """
            using NanoVideo.Core.Assets;
            using NanoVideo.Scripting;

            [ScriptedImporter(1, "palette", Id = "demo")]
            public sealed class ReadPalette : ScriptedImporter
            {
                [Input("image", "Image")] public AssetRef<AssetInfo> Image { get; set; }
                public override void OnImportAsset(AssetImportContext context)
                {
                    context.DependsOnSourceAsset(Image.Id);
                    var icon = Image.Id.ToString();
                    var palette = new Palette { Image = Image, Nested = [Image], Title = context.ReadAllText() };
                    context.AddObjectToAsset("palette", palette, "Palette", icon);
                    context.AddObjectToAsset("score", new EventScoreAsset(), "Notes", icon);
                    context.SetMainObject("palette");
                }
            }
            """);
        using (var bitmap = new SKBitmap(16, 16))
        {
            bitmap.Erase(new(20, 153, 146));
            using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(Path.Combine(dir, "chip.png"), png.ToArray());
        }
        file = AssetDatabase.Refresh(file);
        var image = Assert.Single(file.Document.Assets);
        File.WriteAllText(Path.Combine(dir, "sample.palette"), image.Id.ToString());
        file = AssetDatabase.Refresh(file);
        var settings = JsonSerializer.Serialize(new { image = new AssetRef<AssetInfo>(image.Id) });
        var input = Assert.Single(file.Document.Resources, item => item.Extension == ".palette");
        var document = file.Document with
        {
            Resources = file.Document.Resources.Select(item => item.Id == input.Id ?
                item with { ImportProfile = new("demo", settings) } : item).ToArray()
        };
        file = ProjectStore.Persist(file with { Document = document });
        var build = ProjectScripts.Compile(file.Document.Scripts);
        Assert.True(build.Success, build.Message);
        var batch = await ProjectImports.PrepareAsync(file, build, true, CancellationToken.None, warmMedia: false);
        Assert.Empty(batch.Errors);
        file = ProjectStore.Persist(file with { Document = batch.Apply(file.Document) });
        return ProjectStore.Open(file.Path);
    }

    private static void Check(ProjectFile file, Guid literal)
    {
        var input = Assert.Single(file.Document.Resources, item => item.Extension == ".palette");
        var image = Assert.Single(file.Document.Assets, item => item.Kind == AssetKind.Image);
        var reader = AssetDatabase.Open(file);
        var children = reader.GetSubAssets(input.Id);
        Assert.Equal(2, children.Length);
        foreach (var child in children)
        {
            Assert.Equal(new AssetOrigin(input.Id, child.LocalKey!, "").StableId(), child.Id);
            Assert.False(child.Missing);
            Assert.False(child.MissingReference);
            var path = AssetDisk.Resolve(file.DirectoryPath, child.Path!);
            Assert.StartsWith(Path.Combine(file.DirectoryPath, "Caches") + Path.DirectorySeparatorChar, path);
            Assert.True(File.Exists(path));
            Assert.False(File.Exists(path + ".meta"));
            Assert.False(File.Exists(Path.Combine(file.DirectoryPath, child.Path!)));
            Assert.Contains(input.Id, reader.GetDependencies(child.Id));
            Assert.Contains(image.Id, reader.GetDependencies(child.Id));
        }
        var main = reader.GetMainAssetAtPath(input.Path)!;
        var palette = reader.LoadAsset<DataAssetDocument>(main.Id)!;
        Assert.Equal("sample.palette", palette.TypeId);
        Assert.Equal(literal.ToString(), palette.Data.GetProperty("title").GetString());
        Assert.Equal(image.Id, palette.Data.GetProperty("link").GetProperty("Id").GetGuid());
        Assert.Equal(image.Id, palette.Data.GetProperty("nested")[0].GetProperty("Id").GetGuid());
        Assert.Equal(image.Id.ToString(), palette.Icon);
        var score = Assert.Single(file.Document.Assets, asset => asset.Kind == AssetKind.Midi);
        Assert.Equal(image.Id.ToString(), score.Icon);
        Assert.Equal(image.Id.ToString(), reader.LoadAsset<DataAssetDocument>(score.Id)!.Icon);
        Assert.Equal(image.Id, JsonSerializer.Deserialize<JsonElement>(input.ImportProfile!.Settings)
            .GetProperty("image").GetProperty("Id").GetGuid());
    }

    [Theory]
    [InlineData(AssetImportAction.Import)]
    [InlineData(AssetImportAction.Copy)]
    public async Task PackageCarriesGeneratedDataAndScoreThroughAReopenedProject(AssetImportAction action)
    {
        var source = await SourceAsync();
        var original = source.Document.Assets.Single(asset => asset.Kind == AssetKind.Image).Id;
        Check(source, original);
        var input = source.Document.Resources.Single(item => item.Extension == ".palette");
        var manifest = AssetPackage.Export(source, [input.Id], Archive);
        Assert.Contains(manifest.Files, entry => entry.Origin?.Key == "palette");
        Assert.Contains(manifest.Files, entry => entry.Media?.Origin?.Key == "score");
        Assert.Contains(manifest.Files, entry => entry.Id == original);
        Assert.Contains(manifest.Files, entry => entry.Path == "Assets/Palette.cs");
        var target = ProjectCreationService.Create(root.FullName, new("Target", 160, 90, new(30)));
        var review = AssetPackage.Open(Archive).Review(target);
        using var plan = review.Prepare(review.Items.ToDictionary(item => item.Id, _ => action));
        var copy = ProjectStore.Open(plan.Commit().Path);
        Assert.Equal(action == AssetImportAction.Import, copy.Document.Assets.Any(asset => asset.Id == original));
        Check(copy, original);
        var build = ProjectScripts.Compile(copy.Document.Scripts);
        Assert.True(build.Success, build.Message);
        var imported = await ProjectImports.PrepareAsync(copy, build, true, CancellationToken.None, warmMedia: false);
        Assert.Empty(imported.Errors);
        Check(copy with { Document = imported.Apply(copy.Document) }, original);
        Check(ProjectStore.Open(source.Path), original);
    }

    [Fact]
    public async Task ExportWithoutDependenciesKeepsOnlyImporterOutputsWithTheirSource()
    {
        var source = await SourceAsync();
        var input = source.Document.Resources.Single(item => item.Extension == ".palette");
        var rig = new RigAsset(Guid.NewGuid(), 64, 64) { Bones = [new(Guid.NewGuid(), "Arm", default, 12)] };
        var mask = new RigMask(Guid.NewGuid(), rig.Id);
        var folder = Path.Combine(source.DirectoryPath, "Assets");
        File.WriteAllText(Path.Combine(folder, "Actor.nvrig"), JsonSerializer.Serialize(rig));
        File.WriteAllText(Path.Combine(folder, "Palette.nvasset"), RigResources.Write(mask));
        source = AssetDatabase.Refresh(source);
        var reader = AssetDatabase.Open(source);
        Assert.Null(reader.GetAssetInfo(mask.Id)!.ParentAssetId);
        var children = reader.GetSubAssets(input.Id);
        Assert.Equal(2, children.Length);
        AssetPackage.Export(source, [input.Id, rig.Id], Archive, includeDependencies: false);
        var files = AssetPackage.Open(Archive).Manifest.Files;
        Assert.Equal(4, files.Length);
        Assert.DoesNotContain(files, file => file.Id == mask.Id);
        foreach (var child in children)
        {
            var entry = Assert.Single(files, file => file.Id == child.Id);
            Assert.True(entry.IsRoot);
            Assert.Equal(input.Id, (entry.Origin ?? entry.Media?.Origin)!.ParentId);
        }
    }

    [Fact]
    public async Task CopyingOnlyTheGeneratedChildrenExtractsIndependentVisibleFiles()
    {
        var source = await SourceAsync();
        var original = source.Document.Assets.Single(asset => asset.Kind == AssetKind.Image).Id;
        var parent = source.Document.Resources.Single(item => item.Extension == ".palette");
        var children = AssetDatabase.Open(source).GetSubAssets(parent.Id);
        var manifest = AssetPackage.Export(source, [parent.Id], Archive);
        var review = AssetPackage.Open(Archive).Review(source);
        var actions = review.Items.ToDictionary(item => item.Id,
            item => children.Any(child => child.Id == item.Id) ? AssetImportAction.Copy : AssetImportAction.Skip);
        var destinations = review.TargetPaths(actions);
        using var plan = review.Prepare(actions);
        var copy = ProjectStore.Open(plan.Commit().Path);
        var reader = AssetDatabase.Open(copy);
        foreach (var child in children)
        {
            var duplicate = reader.GetAssetInfo(plan.ImportedAssets[child.Id])!;
            Assert.Null(duplicate.ParentAssetId);
            Assert.False(AssetDisk.IsImportOutput(duplicate.Path!));
            Assert.Equal(destinations[child.Id], duplicate.Path);
            Assert.True(File.Exists(Path.Combine(copy.DirectoryPath, duplicate.Path!) + ".meta"));
            Assert.Equal(original.ToString(), reader.LoadAsset<DataAssetDocument>(duplicate.Id)!.Icon);
        }
        Assert.Equal(2, reader.GetSubAssets(parent.Id).Length);
        Assert.Equal(manifest.Files.Length, review.Items.Length);
    }

    [Fact]
    public async Task CopyOfStandaloneDataAndScoresRebindsIconsAndNestedRefs()
    {
        var source = await SourceAsync();
        var original = source.Document.Assets.Single(asset => asset.Kind == AssetKind.Image).Id;
        var palette = source.Document.Resources.Single(item => item.Origin?.Key == "palette");
        var score = source.Document.Assets.Single(item => item.Origin?.Key == "score");
        var folder = Path.Combine(source.DirectoryPath, "Assets");
        File.WriteAllText(Path.Combine(folder, "Custom.nvasset"), palette.Source);
        File.Copy(AssetCatalog.Resolve(source, score), Path.Combine(folder, "Score.nvasset"));
        source = AssetDatabase.Refresh(source);
        var data = source.Document.Resources.Single(item => item.Path == "Assets/Custom.nvasset");
        var notes = source.Document.Assets.Single(item => item.Path == "Assets/Score.nvasset");
        var manifest = AssetPackage.Export(source, [data.Id, notes.Id], Archive);
        Assert.Equal(3, manifest.Files.Length);
        var review = AssetPackage.Open(Archive).Review(source);
        using var plan = review.Prepare(review.Items.ToDictionary(item => item.Id, _ => AssetImportAction.Copy));
        var result = ProjectStore.Open(plan.Commit().Path);
        var reader = AssetDatabase.Open(result);
        var standalone = reader.LoadAsset<DataAssetDocument>(plan.ImportedAssets[data.Id])!;
        var newImage = plan.ImportedAssets[original];
        Assert.Equal(newImage, standalone.Data.GetProperty("nested")[0].GetProperty("Id").GetGuid());
        Assert.Equal(original.ToString(), standalone.Data.GetProperty("title").GetString());
        Assert.Equal(newImage.ToString(), standalone.Icon);
        Assert.Equal(newImage.ToString(), reader.LoadAsset<DataAssetDocument>(plan.ImportedAssets[notes.Id])!.Icon);
        Assert.Equal(original.ToString(), reader.LoadAsset<DataAssetDocument>(notes.Id)!.Icon);
    }

    [Fact]
    public async Task DamagedGeneratedDataDoesNotBlockOpeningAndReimporting()
    {
        var source = await SourceAsync();
        var image = source.Document.Assets.Single(asset => asset.Kind == AssetKind.Image).Id;
        var data = Assert.Single(source.Document.Resources, item => item.Origin is not null);
        File.WriteAllBytes(AssetDisk.Resolve(source.DirectoryPath, data.Path), [0xff, 0xff]);
        var file = ProjectOpenPlan.Read(source.Path).Complete(true);
        Assert.True(file.Document.Resources.Single(item => item.Id == data.Id).Missing);
        var build = ProjectScripts.Compile(file.Document.Scripts);
        var import = await ProjectImports.PrepareAsync(file, build, true, default, warmMedia: false);
        Assert.Empty(import.Errors);
        Assert.Equal(0, import.CacheHits);
        Check(file with { Document = import.Apply(file.Document) }, image);
    }

    [Fact]
    public async Task SaveAsKeepsGeneratedChildrenReadableWithoutMutableMetadata()
    {
        var source = await SourceAsync();
        var original = source.Document.Assets.Single(asset => asset.Kind == AssetKind.Image).Id;
        var copy = ProjectCreationService.Create(root.FullName, source.Document with { Name = "Copy" }, source);
        Check(ProjectStore.Open(copy.Path), original);
        Check(ProjectStore.Open(source.Path), original);
    }

    public void Dispose() => root.Delete(true);
}
