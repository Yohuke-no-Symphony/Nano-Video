using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Tests;

public sealed class ProjectManifestRevisionTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-manifest-");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExternalManifestChangesBeforeSaveAreNotOverwritten(bool reopen)
    {
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Original"));
        var opened = reopen ? ProjectStore.Open(file.Path) : file;
        var edited = opened with { Document = opened.Document with { Name = "Working copy" } };
        var external = File.ReadAllText(file.Path).Replace("Original", "External", StringComparison.Ordinal);
        File.WriteAllText(file.Path, external);
        Assert.True(TimelineFiles.HasExternalChanges(edited));
        Assert.Throws<IOException>(() => ProjectWritePlan.Prepare(edited));
        Assert.Throws<IOException>(() => ProjectWritePlan.PrepareResources(edited));
        Assert.Equal(external, File.ReadAllText(file.Path));
        Assert.Equal("Working copy", edited.Document.Name);
        Assert.Empty(Directory.EnumerateDirectories(file.DirectoryPath, ".nv-write-*"));
    }

    [Fact]
    public void SaveAndCopyKeepIndependentBaselinesAndDeletedManifestCannotBeRecreatedByAutosave()
    {
        var original = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Source"));
        var saved = ProjectStore.Persist(original with { Document = original.Document with { Name = "After" } });
        Assert.False(TimelineFiles.HasExternalChanges(saved));
        Assert.True(TimelineFiles.HasExternalChanges(original));
        var copy = ProjectCreationService.Create(root.FullName, saved.Document with { Name = "Copy" }, saved);
        Assert.False(TimelineFiles.HasExternalChanges(copy));
        File.Delete(saved.Path);
        Assert.Throws<IOException>(() => ProjectStore.Persist(saved));
        Assert.False(File.Exists(saved.Path));
        Assert.False(TimelineFiles.HasExternalChanges(ProjectStore.Persist(copy)));
    }

    public void Dispose() => root.Delete(true);
}
