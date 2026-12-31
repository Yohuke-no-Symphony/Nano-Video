using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Export.Tests;

public sealed class AssetImportCacheTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory();

    [Fact]
    public async Task AllRegisteredTypesHaveReusableRecordsAndRecoverAfterDamage()
    {
        var file = Create();
        var directory = Directory.CreateDirectory(Path.Combine(file.DirectoryPath, "Assets", "Types"));
        foreach (var name in new[] { "Font.ttf", "Shader.hlsli", "code.cs", "config.json", "ui.axaml", "style.nvstyle",
                     "Material.nvmat", "Pose.nvpose", "Action.nvanim", "Rig.nvrig", "State.nvcontroller", "Data.nvasset" })
        {
            File.WriteAllText(Path.Combine(directory.FullName, name), "{}");
        }
        file = AssetDatabase.Refresh(file);
        var items = AssetDatabase.DescribeAssets(file.Document).Where(item => item.Id != AssetFolders.Root).ToArray();
        Assert.Contains(items, item => item.Type == AssetType.Script);
        Assert.Contains(items, item => item.Type == AssetType.Graph);
        Assert.Contains(items, item => item.Type == AssetType.Timeline);
        Assert.Contains(items, item => item.Type == AssetType.Font);
        var first = await Prepare(file);
        Assert.Equal(items.Length, first.RebuiltAssets);
        var files = items.Select(item => Record(file, item.Id)).ToArray();
        var stamps = files.Select(AssetDisk.Stamp).ToArray();
        var next = await Prepare(file);
        Assert.Equal(0, next.RebuiltAssets);
        Assert.Equal(items.Length, next.ReusedAssets);
        Assert.Equal(stamps, files.Select(AssetDisk.Stamp));
        var damaged = Record(file, file.Document.TimelineId);
        var good = File.ReadAllText(damaged);
        File.WriteAllText(damaged, "{");
        Assert.Equal(1, (await Prepare(file)).RebuiltAssets);
        File.WriteAllText(damaged, good.Replace("References\":[]", "References\":[\"00000000-0000-0000-0000-000000000001\"]"));
        Assert.Equal(1, (await Prepare(file)).RebuiltAssets);
        Assert.Equal(items.Length, (await Prepare(file, AssetFolders.Root)).RebuiltAssets);
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ProjectImports.PrepareAsync(file, null, false, cancel.Token));
        Assert.Equal(0, (await Prepare(file)).RebuiltAssets);
    }

    [Fact]
    public async Task SameStampEditsMetadataAndForceInvalidateTransitiveDependenciesIncludingCycles()
    {
        var file = Create();
        var source = Path.Combine(file.DirectoryPath, "Assets", "input.txt");
        File.WriteAllText(source, "one");
        file = AssetDatabase.Refresh(file);
        var id = Assert.Single(file.Document.Resources).Id;
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        ProjectResource Add(Guid owner, params Guid[] targets)
        {
            var data = DataAssetDocument.From(new { Items = targets.Select(target => new { Id = target }) }, "Settings");
            var item = new ProjectResource(owner, $"Assets/{owner:N}.nvasset", JsonSerializer.Serialize(data));
            File.WriteAllText(AssetDisk.Resolve(file.DirectoryPath, item.Path), item.Source);
            return item;
        }
        file = file with { Document = file.Document with
        {
            Resources = [.. file.Document.Resources, Add(first, id, second), Add(second, first)]
        } };
        await Prepare(file);
        Assert.Equal(0, (await Prepare(file)).RebuiltAssets);
        var stamp = File.GetLastWriteTimeUtc(source);
        File.WriteAllText(source, "two");
        File.SetLastWriteTimeUtc(source, stamp);
        Assert.Equal(3, (await Prepare(file)).RebuiltAssets);
        File.AppendAllText(source + ".meta", " ");
        Assert.Equal(3, (await Prepare(file)).RebuiltAssets);
        Assert.Equal(3, (await Prepare(file, id)).RebuiltAssets);
        Assert.Equal(0, (await Prepare(file)).RebuiltAssets);
        var items = AssetDatabase.DescribeAssets(file.Document);
        var index = new AssetImportIndex(file.DirectoryPath, file.Document, items);
        Assert.Equal(AssetDatabase.Dependencies(file.Document, first), index.References(items.Single(a => a.Id == first)));
    }

    [Fact]
    public async Task MissingImageArtifactIsRebuiltAndDeletingAnAssetKeepsSharedContent()
    {
        var file = Create();
        using var bitmap = new SKBitmap(16, 16);
        bitmap.Erase(SKColors.Green);
        using var bytes = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        foreach (var name in new[] { "a.png", "b.png" })
        {
            File.WriteAllBytes(Path.Combine(file.DirectoryPath, "Assets", name), bytes.ToArray());
        }
        file = AssetDatabase.Refresh(file);
        await Prepare(file);
        var folder = Path.Combine(file.DirectoryPath, "Caches", "imports");
        var thumbnail = Assert.Single(Directory.GetFiles(folder, "*.thumb"));
        File.Delete(thumbnail);
        Assert.True((await Prepare(file)).RebuiltAssets > 0);
        Assert.True(File.Exists(thumbnail));
        Assert.Equal(0, (await Prepare(file)).RebuiltAssets);
        var unrelated = Path.Combine(folder, "notes.txt");
        File.WriteAllText(unrelated, "keep");
        var removed = file.Document.Assets[0];
        file = file with { Document = file.Document with { Assets = [file.Document.Assets[1]] } };
        await Prepare(file);
        Assert.False(File.Exists(Record(file, removed.Id)));
        Assert.True(File.Exists(thumbnail));
        file = file with { Document = file.Document with { Assets = [] } };
        await Prepare(file);
        Assert.False(File.Exists(thumbnail));
        Assert.True(File.Exists(AssetDisk.Resolve(file.DirectoryPath, removed.Path)));
        Assert.Equal("keep", File.ReadAllText(unrelated));
    }

    [Fact]
    public async Task LinkedRecordDirectoryCannotRedirectPublication()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }
        var file = Create();
        var outside = Directory.CreateDirectory(Path.Combine(root.FullName, "outside"));
        var cache = Directory.CreateDirectory(Path.Combine(file.DirectoryPath, "Caches"));
        Directory.CreateSymbolicLink(Path.Combine(cache.FullName, "AssetDatabase"), outside.FullName);
        await Assert.ThrowsAsync<InvalidDataException>(() => ProjectImports.PrepareAsync(file, null, false, default));
        Assert.Empty(outside.GetFileSystemInfos());
    }

    private ProjectFile Create() => ProjectCreationService.Create(root.FullName, new("Cache", 64, 64, new(30))
    {
        Graphs = [Subgraphs.Create("Graph")]
    });

    private static string Record(ProjectFile file, Guid id) =>
        Path.Combine(file.DirectoryPath, "Caches", "AssetDatabase", $"{id:N}.json");

    private static async Task<ImportBatch> Prepare(ProjectFile file, params Guid[] force)
    {
        var result = await ProjectImports.PrepareAsync(file, null, false, default, force: force.ToHashSet());
        Assert.Empty(result.Errors);
        return result;
    }

    public void Dispose() => root.Delete(true);
}
