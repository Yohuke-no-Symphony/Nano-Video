using CommunityToolkit.Mvvm.ComponentModel;
using VisualMusic.Application.Library;
using VisualMusic.Application.Projects;
using VisualMusic.Core.Graph;
using VisualMusic.Core.Projects;

namespace VisualMusic.Desktop.Library;

internal sealed partial class LibraryViewModel(LibraryCatalog catalog) : ObservableObject
{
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

    public string[] Scopes { get; } = ["全部", "内置", "个人"];
    public string[] Kinds { get; } = ["全部", "模板", "节点组"];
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
    private bool canSaveTemplate;

    [ObservableProperty]
    private bool canSaveGroup;

    public bool CanDelete => Current is { BuiltIn: false };
    public bool HasMessage => !string.IsNullOrEmpty(Message);
    public bool CanUse => Current is not null;
    public string UseLabel => Current?.IsTemplate == true ? "从模板新建" : "插入节点组";
    public string? ProjectName => file?.Document.Name;
    public LibraryEntry? RequestedTemplate { get; private set; }

    public event Action<NodeGraph>? GraphChanged;
    public event Action<ProjectDocument>? TemplateRequested;
    public event Action<ProjectDocument>? ProjectChanged;

    public void SetContext(ProjectFile? project, NodeGraph currentGraph, IReadOnlySet<Guid> selection, ProjectDocument? document = null)
    {
        file = project;
        unsaved = document;
        graph = currentGraph;
        selected = selection;
        CanSaveTemplate = file is not null;
        CanSaveGroup = selected.Count > 0;
    }

    public void Refresh()
    {
        resources = [.. catalog.ListTemplates(), .. catalog.ListGroups()];
        FilterItems();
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
        Visible = resources.Where(entry =>
            (Scope <= 0 || entry.BuiltIn == (Scope == 1)) && (Kind <= 0 || entry.IsTemplate == (Kind == 1)) &&
            (entry.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            entry.KindLabel.Contains(query, StringComparison.Ordinal) ||
            entry.OriginLabel.Contains(query, StringComparison.Ordinal))).ToArray();
        Current = previous is not null && Visible.Contains(previous) ? previous : Visible.FirstOrDefault();
    }

    public async Task SaveAsync(string name, bool template)
    {
        if (template && file is null)
        {
            throw new InvalidOperationException("请先创建工程。");
        }
        var source = file;
        var snapshot = unsaved;
        var sourceGraph = graph;
        var selection = selected.ToHashSet();
        var entry = await Task.Run(() => template && source is not null
            ? catalog.SaveTemplate(name, source)
            : catalog.SaveGroup(name, source, sourceGraph, selection, snapshot));
        Filter = "";
        Scope = 2;
        Kind = template ? 1 : 2;
        Refresh();
        Current = entry;
    }

    public void Delete(LibraryEntry entry)
    {
        catalog.Delete(entry);
        Refresh();
    }

    public Func<Task<bool>>? ConfirmCode { get; set; }

    public async Task UseAsync(LibraryEntry entry, double? x = null, double? y = null)
    {
        if (entry.IsTemplate)
        {
            var template = catalog.OpenTemplate(entry);
            RequestedTemplate = entry;
            TemplateRequested?.Invoke(template.Document);
            return;
        }

        if (ConfirmCode is not null && catalog.GroupHasCode(entry) && !await ConfirmCode())
        {
            return;
        }
        var target = file;
        var original = graph;
        var current = target?.Document ?? unsaved;
        var result = await Task.Run(() => catalog.InsertGroup(entry, target, original, x, y, current));
        if (!ReferenceEquals(graph, original) || current != (file?.Document ?? unsaved))
        {
            throw new InvalidOperationException("工程已经更改，请重新插入节点组。");
        }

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
    }
}
