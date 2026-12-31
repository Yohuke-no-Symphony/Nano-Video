using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.NodeEditor;
using NanoVideo.Desktop.Tasks;
using NanoVideo.Desktop.Workbench;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Library;

public sealed partial class LibraryView : UserControl
{
    internal static DataFormat<LibraryEntry> GroupFormat { get; } = DataFormat.CreateInProcessFormat<LibraryEntry>("NanoVideo.NodeGroup");
    private static readonly DataFormat<string> nativeFormat = DataFormat.CreateStringApplicationFormat("NanoVideo.NodeGroup.Label");
    private readonly LibraryViewModel model;
    private GraphEditorView? editor;
    private PointerPressedEventArgs? dragStart;
    private Point origin;
    private LibraryEntry? dragging;

    public LibraryView() : this(UserDataDirectory.Current)
    {
    }

    public LibraryView(string directory) : this(directory, null)
    {
    }

    internal LibraryView(string directory, StudioTaskScope? operations)
    {
        model = new(new(directory), operations);
        DataContext = model;
        InitializeComponent();
        ResourcesList.AddHandler(PointerPressedEvent, OnBeginDrag, RoutingStrategies.Tunnel, true);
        ResourcesList.AddHandler(PointerMovedEvent, OnDrag, RoutingStrategies.Tunnel, true);
        ResourcesList.AddHandler(PointerReleasedEvent, (_, _) => dragging = null, RoutingStrategies.Tunnel, true);
        AttachedToVisualTree += (_, _) =>
        {
            UiLanguage.Changed += model.RefreshLabels;
            Refresh();
        };
        DetachedFromVisualTree += (_, _) => UiLanguage.Changed -= model.RefreshLabels;
    }

    internal Guid ProjectId { get; set; }
    internal event Action<Exception, string?>? Failed;

    internal Func<Task<bool>>? ConfirmCode
    {
        set => model.ConfirmCode = value;
    }

    internal Func<LibraryEntry, Task>? CreateProject
    {
        set => model.CreateProject = value;
    }

    internal Func<TimelineTemplate, Task>? CreateTimeline
    {
        set => model.CreateTimeline = value;
    }

    public event Action<NodeGraph>? GraphChanged
    {
        add => model.GraphChanged += value;
        remove => model.GraphChanged -= value;
    }

    public event Action<ProjectDocument>? ProjectChanged
    {
        add => model.ProjectChanged += value;
        remove => model.ProjectChanged -= value;
    }

    public void SetContext(ProjectFile? file, NodeGraph graph, IReadOnlySet<Guid> selectedIds,
        ProjectDocument? unsaved = null, bool editable = true)
    {
        model.SetContext(file, graph, selectedIds, unsaved, editable);
    }

    public void AttachDropTarget(GraphEditorView target)
    {
        if (editor is not null)
        {
            editor.Canvas.RemoveHandler(DragDrop.DragOverEvent, OnDragOver);
            editor.Canvas.RemoveHandler(DragDrop.DropEvent, OnDrop);
        }
        editor = target;
        DragDrop.SetAllowDrop(target.Canvas, true);
        target.Canvas.AddHandler(DragDrop.DragOverEvent, OnDragOver);
        target.Canvas.AddHandler(DragDrop.DropEvent, OnDrop);
    }

    private void OnRefresh(object? sender, RoutedEventArgs e) => Refresh();

    private void OnResourceKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && model.Current is { } item)
        {
            e.Handled = true;
            _ = UseAsync(item);
        }
    }

    private void Refresh()
    {
        _ = RunAsync(() =>
        {
            model.Refresh();
            return Task.CompletedTask;
        });
    }

    private void OnUse(object? sender, RoutedEventArgs e)
    {
        if (model.Current is { } item)
        {
            _ = UseAsync(item);
        }
    }

    private void OnDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (FindEntry(e.Source) is { } entry)
        {
            _ = UseAsync(entry);
        }
    }

    private void OnSaveTemplate(object? sender, RoutedEventArgs e) => _ = SaveAsync(true);

    private void OnSaveGroup(object? sender, RoutedEventArgs e) => _ = SaveAsync(false);

    private Task SaveAsync(bool template) => RunAsync(async () =>
    {
        var name = new TextBox { Text = template ? model.ProjectName : "", PlaceholderText = UiLanguage.Get("LibraryName") };
        var text = UiLanguage.Get(template ? "LibraryTemplateCopy" : "LibraryGroupCopy");
        var actions = Row();
        var title = UiLanguage.Get(template ? "LibrarySavePersonalTemplate" : "LibrarySaveGroup");
        var dialog = Dialog(title, Column(name, Label(text, 12), actions), 368);
        actions.Children.Add(Button(UiLanguage.Get("Save"), () => dialog.Close(true), true));
        actions.Children.Add(Button(UiLanguage.Get("Cancel"), () => dialog.Close(false)));
        if (await dialog.ShowDialog<bool>((Window)TopLevel.GetTopLevel(this)!))
        {
            await model.SaveAsync(name.Text?.Trim() ?? "", template);
        }
    });

    private void OnDelete(object? sender, RoutedEventArgs e)
    {
        if (model.Current is not { BuiltIn: false } current)
        {
            return;
        }

        _ = RunAsync(async () =>
        {
            var owner = (Window)TopLevel.GetTopLevel(this)!;
            var message = UiLanguage.Format("LibraryConfirmDelete", current.Name);
            if (await Choose(owner, UiLanguage.Get("LibraryDelete"), message, UiLanguage.Get("DeleteLabel"), UiLanguage.Get("Cancel")) == 1)
            {
                await model.DeleteAsync(current);
            }
        }, path: current.Path);
    }

    private async Task RunAsync(Func<Task> action, bool disableControls = true, string? path = null)
    {
        if (model.Busy)
        {
            return;
        }

        var project = ProjectId;
        model.Busy = disableControls;
        try
        {
            await action();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException
            or JsonException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            if (project == ProjectId)
            {
                Failed?.Invoke(ex, path);
            }
        }
        finally
        {
            if (disableControls)
            {
                model.Busy = false;
            }
        }
    }

    private Task UseAsync(LibraryEntry entry, Point? position = null) => RunAsync(async () =>
    {
        await model.UseAsync(entry, position?.X, position?.Y);
        if (!entry.IsTemplate && position is null)
        {
            editor?.Canvas.Fit();
        }
    }, path: entry.Path);

    private static LibraryEntry? FindEntry(object? source)
    {
        return (source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext as LibraryEntry;
    }

    private void OnBeginDrag(object? sender, PointerPressedEventArgs e)
    {
        dragStart = e;
        origin = e.GetPosition(this);
        dragging = model.HasEditableGraph && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed &&
            FindEntry(e.Source) is { IsTemplate: false } entry ? entry : null;
    }

    private void OnDrag(object? sender, PointerEventArgs e)
    {
        if (dragging is not { } entry || dragStart is not { } start ||
            !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || ((Vector)(e.GetPosition(this) - origin)).Length < 5)
        {
            return;
        }

        dragging = null;
        dragStart = null;
        _ = RunAsync(async () =>
        {
            using DataTransfer transfer = new();
            var item = DataTransferItem.Create(GroupFormat, entry);
            item.Set(nativeFormat, entry.Name);
            transfer.Add(item);
            await DragDrop.DoDragDropAsync(start, transfer, DragDropEffects.Copy);
        }, disableControls: false, path: entry.Path);
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        if (model.HasEditableGraph && e.DataTransfer.TryGetValue(GroupFormat) is not null)
        {
            e.DragEffects = DragDropEffects.Copy;
            e.Handled = true;
        }
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        if (!model.HasEditableGraph || editor is null || e.DataTransfer.TryGetValue(GroupFormat) is not { } entry)
        {
            return;
        }
        var canvas = editor.Canvas;
        var point = (e.GetPosition(canvas) - canvas.ToScreen(default)) / canvas.Zoom;
        e.DragEffects = DragDropEffects.Copy;
        e.Handled = true;
        _ = UseAsync(entry, point);
    }
}
