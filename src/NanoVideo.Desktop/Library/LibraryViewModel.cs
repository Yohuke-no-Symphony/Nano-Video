using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Application.Tasks;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Tasks;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Library;

internal sealed partial class LibraryViewModel(LibraryCatalog catalog, StudioTaskScope? operations = null) : ObservableObject
{
    private readonly StudioTaskScope tasks = operations ?? new(new StudioTaskService(), static () => null);
    private ProjectFile? file;
    private ProjectDocument? unsaved;
    private NodeGraph graph = new([], []);
    private IReadOnlySet<Guid> selected = new HashSet<Guid>();
    private LibraryEntry[] resources = [];

    [ObservableProperty]
    private string filter = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Empty))]
    private LibraryEntry[] visible = [];

    [ObservableProperty]
    private int scope;

    [ObservableProperty]
    private int kind;

    public UiLabel[] Scopes { get; } =
        [UiLanguage.Resource("LibraryAll"), UiLanguage.Resource("LibraryBuiltIn"), UiLanguage.Resource("LibraryPersonal")];

    public bool Empty => Visible.Length == 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDelete))]
    [NotifyPropertyChangedFor(nameof(CanUse))]
    [NotifyPropertyChangedFor(nameof(UseLabel))]
    private LibraryEntry? current;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    private string message = "";

    [ObservableProperty]
    private bool busy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UseLabel))]
    private bool canSaveTemplate;

    [ObservableProperty]
    private bool canSaveGroup;

    public bool CanDelete => Current is { BuiltIn: false };
    public bool HasMessage => !string.IsNullOrEmpty(Message);
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUse))]
    private bool hasEditableGraph;

    public bool CanUse => Current is not null && (Current.IsTemplate || HasEditableGraph);
    public string UseLabel => UiLanguage.Get(Current?.IsTemplate == true
        ? CanSaveTemplate ? "NewTimelineLabel" : "LibraryFromTemplate"
        : "LibraryInsertGroup");
    public string? ProjectName => file?.Document.Name;

    public event Action<NodeGraph>? GraphChanged;
    public event Action<ProjectDocument>? ProjectChanged;
    public Func<LibraryEntry, Task>? CreateProject { get; set; }
    public Func<TimelineTemplate, Task>? CreateTimeline { get; set; }

    public void SetContext(ProjectFile? project, NodeGraph currentGraph, IReadOnlySet<Guid> selection,
        ProjectDocument? document = null, bool editable = true)
    {
        file = project;
        unsaved = document;
        graph = currentGraph;
        selected = selection;
        CanSaveTemplate = file is not null;
        HasEditableGraph = editable;
        CanSaveGroup = editable && selected.Count > 0;
    }

    private LibraryEntry[] ReadResources() => [.. catalog.ListTemplates(), .. catalog.ListGroups()];

    public void Refresh() => Refresh(ReadResources());

    private void Refresh(LibraryEntry[] entries)
    {
        resources = entries;
        FilterItems();
        OnPropertyChanged(nameof(UseLabel));
    }

    public void RefreshLabels()
    {
        // Rebind localized built-in names without rescanning the personal library.
        resources = resources.Select(entry => entry.BuiltIn ? entry with { } : entry).ToArray();
        FilterItems();
        OnPropertyChanged(nameof(UseLabel));
    }

    partial void OnFilterChanged(string value)
    {
        FilterItems();
    }

    partial void OnScopeChanged(int value) => FilterItems();
    partial void OnKindChanged(int value) => FilterItems();

    private void FilterItems()
    {
        var query = Filter?.Trim() ?? "";
        var previous = Current;
        var template = UiLanguage.Get("ProjectTemplate");
        var group = UiLanguage.Get("NodeGroup");
        var builtIn = UiLanguage.Get("LibraryBuiltIn");
        var personal = UiLanguage.Get("LibraryPersonal");
        Visible = resources.Where(entry =>
            (Scope <= 0 || entry.BuiltIn == (Scope == 1)) && (Kind <= 0 || entry.IsTemplate == (Kind == 1)) &&
            (entry.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            (entry.IsTemplate ? template : group).Contains(query, StringComparison.OrdinalIgnoreCase) ||
            (entry.BuiltIn ? builtIn : personal).Contains(query, StringComparison.OrdinalIgnoreCase))).ToArray();
        Current = previous is not null && Visible.Contains(previous) ? previous : Visible.FirstOrDefault();
    }

    public async Task SaveAsync(string name, bool template)
    {
        if (template && file is null)
        {
            throw new InvalidOperationException(UiLanguage.Get("ProjectRequired"));
        }
        var source = file;
        var snapshot = unsaved;
        var sourceGraph = graph;
        var selection = selected.ToHashSet();
        var (entry, entries) = await tasks.RunAsync(template ? "Tasks.SaveTemplate" : "Tasks.SaveGroup", context =>
        {
            context.ReportProgress(new(Detail: name));
            return Task.Run(() =>
            {
                var saved = template && source is not null
                    ? catalog.SaveTemplate(name, source)
                    : catalog.SaveGroup(name, source, sourceGraph, selection, snapshot);
                return (saved, ReadResources());
            });
        }, resource: catalog.TargetPath(name, template));
        Filter = "";
        Scope = 2;
        Kind = template ? 1 : 2;
        Refresh(entries);
        Current = entry;
    }

    public async Task DeleteAsync(LibraryEntry entry)
    {
        var entries = await tasks.RunAsync("Tasks.DeleteLibraryEntry", context =>
        {
            context.ReportProgress(new(Detail: entry.Name));
            return Task.Run(() =>
            {
                catalog.Delete(entry);
                return ReadResources();
            });
        }, resource: entry.Path);
        Refresh(entries);
    }

    public Func<Task<bool>>? ConfirmCode { get; set; }

    public async Task UseAsync(LibraryEntry entry, double? x = null, double? y = null)
    {
        if (entry.IsTemplate)
        {
            if (file is not { } project)
            {
                if (CreateProject is not null)
                {
                    await CreateProject(entry);
                }
                return;
            }
            var template = await tasks.RunAsync("Tasks.LoadTemplate", async context =>
            {
                context.ReportProgress(new(Detail: entry.Name));
                var loaded = await Task.Run(() => catalog.OpenTimelineTemplate(entry), context.CancellationToken);
                context.CancellationToken.ThrowIfCancellationRequested();
                return loaded;
            }, restrictEditing: false, canCancel: true, resource: entry.Path);
            if (template.HasCode && ConfirmCode is not null && !await ConfirmCode())
            {
                return;
            }
            if (file != project)
            {
                throw new InvalidOperationException(UiLanguage.Get("LibraryTemplateChanged"));
            }
            if (CreateTimeline is not null)
            {
                await CreateTimeline(template);
            }
            return;
        }

        if (!HasEditableGraph)
        {
            return;
        }
        var target = file;
        var original = graph;
        var current = target?.Document ?? unsaved;
        await tasks.RunAsync("Tasks.InsertGroup", async context =>
        {
            context.ReportProgress(new(Detail: entry.Name));
            if (ConfirmCode is { } confirm && await Task.Run(() => catalog.GroupHasCode(entry), context.CancellationToken))
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (!await confirm())
                {
                    throw new OperationCanceledException();
                }
            }

            CheckTarget();
            context.EnterCommit();
            var result = await Task.Run(() => catalog.InsertGroup(entry, target, original, x, y, current));
            CheckTarget();
            if (current is null || result.Assets.Length == current.Assets.Length
                && result.Graphs.Length == current.Graphs.Length
                && result.Scripts.Length == current.Scripts.Length && result.Folders.Length == current.Folders.Length
                && result.AssetFolderIds.Count == current.AssetFolderIds.Count
                && result.ScriptFolderIds.Count == current.ScriptFolderIds.Count)
            {
                GraphChanged?.Invoke(result.Graph!);
            }
            else
            {
                ProjectChanged?.Invoke(result);
            }
        }, canCancel: true, resource: entry.Path);

        void CheckTarget()
        {
            if (!HasEditableGraph || !ReferenceEquals(graph, original) || current != (file?.Document ?? unsaved))
            {
                throw new InvalidOperationException(UiLanguage.Get("LibraryGroupChanged"));
            }
        }
    }
}
