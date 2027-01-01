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
        Assert.Contains("Audio", Directory.GetDirectories(Path.Combine(directory, "Caches")).Select(Path.GetFileName));
        Assert.Equal("pcm", File.ReadAllText(Path.Combine(directory, "Caches", "Audio", "samples.f32")));
        Assert.False(File.Exists(previous));
        Assert.Equal(data, File.ReadAllBytes(AssetCatalog.Resolve(opened, child)));
        Assert.Equal("user", File.ReadAllText(unrelated));
        Assert.Equal("original", File.ReadAllText(Path.Combine(directory, parent.Path)));
    }

    [Fact]
    public void ConfirmedOpenNormalizesCacheFoldersOnceAndPreservesGeneratedObjects()
    {
        var project = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Existing"));
        var cache = Path.Combine(project.DirectoryPath, "Caches");
        var names = new Dictionary<string, string>
        {
            ["imports"] = "Imports", ["imported/objects"] = "Imported/Objects", ["audio"] = "Audio",
            ["spectrum"] = "Spectrum", ["timeline-audio"] = "TimelineAudio", ["beats"] = "Beats",
            ["ide/lib"] = "IDE/Lib", ["ide/bin"] = "IDE/Bin", ["ide/obj"] = "IDE/Obj",
            ["ScriptAssemblies"] = "ScriptAssemblies", ["AssetDatabase"] = "AssetDatabase", ["personal"] = "personal"
        };
        foreach (var previous in names.Keys)
        {
            var folder = Directory.CreateDirectory(Path.Combine(cache, previous));
            File.WriteAllText(Path.Combine(folder.FullName, "entry"), previous);
        }
        var plan = ProjectOpenPlan.Read(project.Path);
        Assert.Contains("imported", Directory.GetDirectories(cache).Select(Path.GetFileName));
        plan.Complete(refresh: false);
        ProjectOpenPlan.Read(project.Path).Complete(refresh: true);
        foreach (var (previous, current) in names)
        {
            var folder = cache;
            foreach (var segment in current.Split('/'))
            {
                Assert.Contains(segment, Directory.GetDirectories(folder).Select(Path.GetFileName));
                folder = Path.Combine(folder, segment);
            }
            Assert.Equal(previous, File.ReadAllText(Path.Combine(folder, "entry")));
        }
    }

    [Fact]
    public void ExistingDestinationIsNotMergedOrReplaced()
    {
        var project = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Collision"));
        var cache = Path.Combine(project.DirectoryPath, "Caches");
        foreach (var folder in new[] { "timeline-audio", "TimelineAudio" })
        {
            Directory.CreateDirectory(Path.Combine(cache, folder));
            File.WriteAllText(Path.Combine(cache, folder, "entry"), folder);
        }
        ProjectOpenPlan.Read(project.Path).Complete(false);
        Assert.Equal("timeline-audio", File.ReadAllText(Path.Combine(cache, "timeline-audio", "entry")));
        Assert.Equal("TimelineAudio", File.ReadAllText(Path.Combine(cache, "TimelineAudio", "entry")));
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
        Assert.Equal(Path.Combine(Environment.CurrentDirectory, "Caches", "Audio"),
            ProjectCache.Resolve(project.CacheProjectDirectory, ProjectCache.AUDIO));
    }

    [Fact]
    public void CachePathsRejectDirectoryAndFileLinks()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }
        var cache = Directory.CreateDirectory(Path.Combine(root.FullName, "Caches"));
        Directory.CreateSymbolicLink(Path.Combine(cache.FullName, "Imported"), root.FullName);
        Assert.Throws<InvalidDataException>(() => AssetDisk.Resolve(root.FullName, "Assets/.nvimport-test.png"));
        File.CreateSymbolicLink(Path.Combine(cache.FullName, "other"), Path.Combine(root.FullName, "target"));
        Assert.Throws<InvalidDataException>(() => ProjectCache.Resolve(root.FullName, "other"));
    }

    public void Dispose() => root.Delete(true);
}
