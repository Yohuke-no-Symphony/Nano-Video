using Avalonia.Headless.XUnit;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Application.Tasks;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Library;
using NanoVideo.Desktop.Startup;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Tasks;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class LibraryTaskTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-library-tasks-");

    [AvaloniaFact]
    public async Task ProjectCreationWaitsForTemplateBeforeTakingTheOnlyExecutionSlot()
    {
        var host = new StudioHost(root.FullName);
        host.Tasks.MaximumConcurrentTasks = 1;
        var scope = new StudioTaskScope(host.Tasks, () => "Source");
        var source = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Source") with { Width = 640 });
        var library = new LibraryViewModel(new(root.FullName), scope);
        library.SetContext(source, new([], []), new HashSet<Guid>());
        await library.SaveAsync("Template", true);
        var template = Assert.IsType<LibraryEntry>(library.Current);
        var draft = new NewProjectViewModel(host, ProjectDocument.CreateDefault("Blank"), null, false, template, scope)
        {
            Name = "Created", Parent = root.FullName
        };
        var created = await draft.CreateAsync().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.NotNull(created);
        Assert.Equal(640, created.Document.Width);
        var copy = new NewProjectViewModel(host, created.Document, created, true, operations: scope)
        {
            Name = "Copy", Parent = root.FullName
        };
        var copied = await copy.CreateAsync();
        Assert.NotNull(copied);
        Assert.Equal(640, ProjectStore.Open(copied.Path).Document.Width);
        await library.DeleteAsync(template);
        Assert.False(File.Exists(template.Path));
        var history = host.Tasks.GetSnapshots();
        Assert.Equal(["Tasks.DeleteLibraryEntry", "Tasks.SaveProjectCopy", "Tasks.CreateProject", "Tasks.SaveTemplate"],
            history.Select(snapshot => snapshot.Name));
        Assert.All(history, snapshot =>
        {
            Assert.Equal(scope.Id, snapshot.ScopeId);
            Assert.Equal(StudioTaskState.Succeeded, snapshot.State);
        });
    }

    [AvaloniaFact]
    public async Task GroupInsertionRejectsAChangedTargetWhileQueuedAndReleasesTheScope()
    {
        var host = new StudioHost(root.FullName);
        var scope = new StudioTaskScope(host.Tasks, () => "Source");
        var library = new LibraryViewModel(new(root.FullName), scope);
        var node = NodeCatalog.Create("Energy", 0, 0);
        var graph = new NodeGraph([node], []);
        library.SetContext(null, graph, new HashSet<Guid> { node.Id });
        await library.SaveAsync("Group", false);
        var group = Assert.IsType<LibraryEntry>(library.Current);
        NodeGraph? inserted = null;
        library.GraphChanged += next => inserted = next;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blocker = scope.RunAsync("Tasks.SaveGroup", _ => release.Task, keepHistory: false);
        var pending = library.UseAsync(group);
        library.SetContext(null, new([], []), new HashSet<Guid>());
        release.SetResult();
        await blocker;
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => pending);
        Assert.Null(inserted);
        Assert.False(scope.IsEditingRestricted);
        var failed = Assert.Single(host.Tasks.GetSnapshots(), snapshot => snapshot.State == StudioTaskState.Failed);
        Assert.Equal("Tasks.InsertGroup", failed.Name);
        Assert.Equal(error.Message, failed.ErrorSummary);
        await library.UseAsync(group);
        Assert.Single(Assert.IsType<NodeGraph>(inserted).Nodes);
        Assert.Equal(StudioTaskState.Succeeded, host.Tasks.GetSnapshots()[0].State);
    }

    public void Dispose() => root.Delete(true);
}
