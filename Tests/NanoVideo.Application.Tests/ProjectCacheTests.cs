using System.Security.Cryptography;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Tests;

public sealed class ProjectCacheTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-project-cache-");

    [Fact]
    public void OpeningAdoptsKnownCacheFilesOnlyAfterConfirmation()
    {
        var project = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Legacy"));
        var directory = project.DirectoryPath;
        var old = Directory.CreateDirectory(Path.Combine(directory, "caches", "audio"));
        File.WriteAllText(Path.Combine(old.FullName, "samples.f32"), "pcm");
        var parent = new ProjectAsset(Guid.NewGuid(), AssetKind.Image, "Assets/source.png");
        File.WriteAllText(Path.Combine(directory, parent.Path), "original");
        var origin = new AssetOrigin(parent.Id, "main", "main");
        var id = origin.StableId();
        byte[] data = [1, 2, 3];
        var hash = Convert.ToHexString(SHA256.HashData(data));
        var child = new ProjectAsset(id, AssetKind.Image, $"Assets/.nvimport-{id:N}-{hash}.png") { Origin = origin };
        ProjectStore.Save(project with { Document = project.Document with { Assets = [parent, child] } });
        var previous = Path.Combine(directory, child.Path);
        File.WriteAllBytes(previous, data);
        var unrelated = Path.Combine(directory, "Assets", ".nvimport-mine.png");
        File.WriteAllText(unrelated, "user");
        var plan = ProjectOpenPlan.Read(project.Path);
        Assert.True(File.Exists(previous));
        Assert.Contains("caches", Directory.GetDirectories(directory).Select(Path.GetFileName));

        var opened = plan.Complete(true);
        Assert.Contains("Caches", Directory.GetDirectories(directory).Select(Path.GetFileName));
        Assert.DoesNotContain("caches", Directory.GetDirectories(directory).Select(Path.GetFileName));
        Assert.Equal("pcm", File.ReadAllText(Path.Combine(directory, "Caches", "audio", "samples.f32")));
        Assert.False(File.Exists(previous));
        Assert.Equal(data, File.ReadAllBytes(AssetCatalog.Resolve(opened, child)));
        Assert.Equal("user", File.ReadAllText(unrelated));
        Assert.Equal("original", File.ReadAllText(Path.Combine(directory, parent.Path)));
    }

    [Fact]
    public void AssetsCannotAddressCachesDirectlyOrUseReservedNamesForSources()
    {
        var directory = root.FullName;
        Assert.Throws<InvalidDataException>(() => AssetDisk.Resolve(directory, "Caches/ScriptAssemblies/Project.dll"));
        Assert.Throws<InvalidDataException>(() => AssetDisk.Resolve(directory, "Assets/.nvimport-sub/fake.nvasset"));
        Assert.Throws<InvalidDataException>(() => AssetDisk.AvailablePath(directory, "Assets", ".nvimport-fake.png"));
        Assert.Throws<InvalidDataException>(() => ProjectCache.Resolve(directory, "..", "Assets"));
        Assert.Throws<InvalidDataException>(() => ProjectCache.Resolve(directory, "imports/../../Assets"));
        Assert.False(Directory.Exists(Path.Combine(directory, "Caches")));
    }

    [Fact]
    public void RelativeProjectNamesResolveCachesWithoutCreatingThem()
    {
        var project = new ProjectFile("Scene.nvproj", ProjectDocument.CreateDefault("Scene"));
        Assert.Equal(Path.Combine(Environment.CurrentDirectory, "Caches", "audio"),
            ProjectCache.Resolve(project.CacheProjectDirectory, "audio"));
    }

    [Fact]
    public void CachePathsRejectDirectoryAndFileLinks()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }
        var cache = Directory.CreateDirectory(Path.Combine(root.FullName, "Caches"));
        Directory.CreateSymbolicLink(Path.Combine(cache.FullName, "imported"), root.FullName);
        Assert.Throws<InvalidDataException>(() => AssetDisk.Resolve(root.FullName, "Assets/.nvimport-test.png"));
        File.CreateSymbolicLink(Path.Combine(cache.FullName, "other"), Path.Combine(root.FullName, "target"));
        Assert.Throws<InvalidDataException>(() => ProjectCache.Resolve(root.FullName, "other"));
    }

    public void Dispose() => root.Delete(true);
}
