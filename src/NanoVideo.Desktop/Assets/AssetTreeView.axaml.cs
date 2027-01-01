using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Assets;

public sealed partial class AssetTreeView : UserControl
{
    public static TimeSpan PingDuration { get; } = TimeSpan.FromSeconds(1.5);
    internal AssetTreeViewModel Model { get; } = new();
    internal event Action<AssetTreeRow[]>? InspectionRequested;
    internal event Action? ImportRequested;
    internal event Action<Guid?>? NewTimelineRequested;
    internal event Action<GraphKind>? NewEffectRequested;
    internal event Action? NewLayerEffectRequested;
    internal event Action<Guid>? CopyGraphRequested;
    internal event Action<string[], Guid?>? FilesDropped;
    internal event Action<Guid>? InsertGraphRequested;
    internal Func<Guid, string?> GraphInsertionError { get; set; } = _ => UiLanguage.Get("GraphOpenFromAssets");
    internal event Action? RefreshRequested;
    internal event Action? RelinkRequested;
    internal event Action<string, Guid>? CreateScriptRequested;
    internal event Action<Guid>? InsertScriptRequested;
    internal event Action<string, Guid?>? ResourceCommandRequested;
    internal Func<Guid, bool> IsComponent { get; set; } = _ => false;
    internal Func<AssetTreeRow, bool> CanOpen { get; set; } = row => !row.Missing;
    internal Func<bool> CanAttachComponent { get; set; } = () => false;
    internal Func<Guid, bool> IsEditorTool { get; set; } = _ => false;
    internal Func<bool> CanRunTool { get; set; } = () => false;
    internal event Action<AssetTreeRow[], Guid>? CopyRequested;
    internal event Action<ProjectDocument>? RemovalRequested;
    internal event Action? ImportFolderRequested;
    internal event Action<AssetTreeRow[]>? PlaceRequested;
    internal event Action<ProjectAsset, NamedSubclip?>? PreviewRequested;
    internal event Action<ProjectAsset>? SubclipsRequested;
    internal event Action<Guid>? ExportScriptRequested;
    internal event Action? ImportScriptRequested;
    internal event Action? OpenProjectRequested;
    private bool rebuilding;
    private AssetTreeRow? pinged;
    private IDisposable? pingTimer;
    private Guid[] savedSelection = [];
    private Guid[] clipboard = [];
    private bool cut;
    private Window Owner => (Window)TopLevel.GetTopLevel(this)!;

    public AssetTreeView() : this(null)
    {
    }

    internal AssetTreeView(WorkbenchStateStore? state)
    {
        DataContext = Model;
        InitializeComponent();
        FolderDivider.RememberWidth(Browser, 120, 75, 80, state,
            store => store.AssetTreeWidth, (store, width) => store.AssetTreeWidth = width);
        InitializeDrag();
        Tree.AddHandler(PointerWheelChangedEvent, OnFileZoom, RoutingStrategies.Tunnel);
        // The tile panel consumes horizontal arrows before the bubbling list handler.
        Tree.AddHandler(KeyDownEvent, (sender, e) =>
        {
            if (e.KeyModifiers == KeyModifiers.None && e.Key is Key.Left or Key.Right &&
                Tree.SelectedItems!.Count == 1 && Tree.SelectedItem is AssetTreeRow row &&
                (row.HasOutputs || e.Key == Key.Left && row.ParentAssetId.HasValue))
            {
                OnTreeKeyDown(sender, e);
            }
        }, RoutingStrategies.Tunnel);
        Model.Rebuilding += () =>
        {
            rebuilding = true;
            savedSelection = Tree.SelectedItems!.OfType<AssetTreeRow>().Select(row => row.Id).ToArray();
        };
        Model.Rebuilt += () =>
        {
            Folders.SelectedItem = Model.CurrentDirectory;
            Tree.SelectedItem = Model.Selected;
            if (savedSelection.Length > 1)
            {
                foreach (var row in Model.Visible.Where(item => savedSelection.Contains(item.Id)))
                {
                    if (!Tree.SelectedItems!.Contains(row))
                    {
                        Tree.SelectedItems.Add(row);
                    }
                }
            }
            Model.SelectionCount = Tree.SelectedItems!.Count;
            rebuilding = false;
        };
        Model.PropertyChanging += (_, e) =>
        {
            if (e.PropertyName == nameof(Model.ThumbnailSize) && Model.TwoColumns && this.IsAttachedToVisualTree())
            {
                KeepVisibleOnZoom();
            }
        };
        Model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Model.Selected) && !rebuilding &&
                (Model.Selected is null || !Tree.SelectedItems!.Contains(Model.Selected)))
            {
                Tree.SelectedItem = Model.Selected;
            }
            if (e.PropertyName == nameof(Model.TwoColumns) && Model.Selected is not null)
            {
                Dispatcher.UIThread.Post(RevealSelection, DispatcherPriority.Loaded);
            }
        };
        Model.FileRequested += row =>
        {
            if (row.Asset is { } asset)
            {
                PreviewRequested?.Invoke(asset, null);
            }
            else if (row.Resource is { Origin: null } resource && OpenInScriptEditor?.Invoke(resource) == true)
            {
                return;
            }
            else if (row.IsRigMask || row.Type is "Rig" or "RigPose" or "RigAnimation" or "RigAnimator" or "Material" or "Include" or "Font" or "TextStyle")
            {
                ResourceCommandRequested?.Invoke("Open", row.Id);
            }
            else if (row.Type != "File")
            {
                _ = ApplyAsync(() => ShowFile(row.FilePath, false));
            }
            else
            {
                _ = ApplyAsync(() => ShowFile(row.FilePath, true));
            }
        };
        AttachedToVisualTree += (_, _) =>
        {
            RefreshMenus();
            UiLanguage.Changed += RefreshMenus;
        };
        DetachedFromVisualTree += (_, _) =>
        {
            UiLanguage.Changed -= RefreshMenus;
            ClearPing();
        };
    }

    internal void Reset()
    {
        ClearPing();
        clipboard = [];
        Tree.SelectedItems!.Clear();
        Model.Reset();
    }

    internal void SelectScript(Guid id) => SelectResource(id);

    internal Guid[] SelectedIds => Tree.SelectedItems!.OfType<AssetTreeRow>().Select(item => item.Id).ToArray();

    internal void SelectResources(AssetTreeRow[] rows)
    {
        ClearPing();
        Tree.SelectedItems!.Clear();
        if (rows.Length > 0)
        {
            Model.RevealResource(rows[0], rows);
            foreach (var row in rows)
            {
                Tree.SelectedItems.Add(row);
            }
            RevealSelection();
        }
        InspectionRequested?.Invoke(rows);
    }

    internal void Ping(AssetTreeRow row)
    {
        ClearPing();
        if (!Model.Visible.Contains(row))
        {
            Model.RevealResource(row, [.. Tree.SelectedItems!.OfType<AssetTreeRow>(), row]);
        }
        pinged = row;
        row.IsPinged = true;
        // A hidden project panel may still be waiting for its first layout.
        Dispatcher.UIThread.Post(() =>
        {
            if (pinged == row && Model.Find(row.Id) == row)
            {
                Tree.ScrollIntoView(row);
            }
        }, DispatcherPriority.Loaded);
        pingTimer = DispatcherTimer.RunOnce(ClearPing, PingDuration);
    }

    private void ClearPing()
    {
        pingTimer?.Dispose();
        pingTimer = null;
        if (pinged is { } row)
        {
            row.IsPinged = false;
            pinged = null;
        }
    }

    internal void SelectResource(Guid id)
    {
        Tree.SelectedItems!.Clear();
        Model.SelectResource(id);
        RevealSelection();
        if (Model.Find(id) is { } row)
        {
            InspectionRequested?.Invoke([row]);
        }
    }

    private void InspectRows(object? sender)
    {
        if (rebuilding)
        {
            return;
        }
        var rows = sender == Folders && Folders.SelectedItem is AssetTreeRow directory
            ? [directory] : Tree.SelectedItems!.OfType<AssetTreeRow>().ToArray();
        InspectionRequested?.Invoke(rows);
    }

    internal void ApplyResource(Guid id) => ResourceCommandRequested?.Invoke("Apply", id);

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!rebuilding)
        {
            Model.SelectionCount = Tree.SelectedItems!.Count;
            Model.Selected = Tree.SelectedItem as AssetTreeRow;
        }
    }

    private void OnFolderChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!rebuilding && Folders.SelectedItem is AssetTreeRow folder)
        {
            Model.Navigate(folder.Id);
        }
    }

    private AssetTreeRow[] Rows()
    {
        if (Model.Selected is not { } row)
        {
            return [];
        }
        return Tree.SelectedItems!.Contains(row) ? Model.TopLevel(Tree.SelectedItems.OfType<AssetTreeRow>()) : [row];
    }

    private static AssetTreeRow? RowAt(object? source) =>
        (source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext as AssetTreeRow;

    private void OnRefresh(object? sender, RoutedEventArgs e) => RefreshRequested?.Invoke();
    private void OnImport(object? sender, RoutedEventArgs e) => ImportRequested?.Invoke();
    private void OnClear(object? sender, RoutedEventArgs e) => Model.Search = null;
    private void OnLayout(object? sender, RoutedEventArgs e) => Model.TwoColumns = !Model.TwoColumns;
    private void OnParent(object? sender, RoutedEventArgs e)
    {
        Model.SelectParent();
        InspectRows(Model.TwoColumns ? Folders : Tree);
    }

    private void OnInsertScript(object? sender, RoutedEventArgs e)
    {
        if (Model.SelectedScript && Model.HasEditableGraph && Model.Selected is { } row)
        {
            InsertScriptRequested?.Invoke(row.Id);
        }
    }

    private void OnFilterKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Model.Search = null;
            FocusSelection();
            e.Handled = true;
        }
        else if (e.Key == Key.Down)
        {
            Model.Selected ??= Model.Visible.FirstOrDefault(row => !row.IsFolder) ?? Model.Visible.FirstOrDefault();
            FocusSelection();
            InspectRows(Tree);
            e.Handled = true;
        }
    }

    private void FocusSelection()
    {
        RevealSelection();
        if (Model.Selected is { } row && Tree.ContainerFromItem(row) is ListBoxItem item)
        {
            item.Focus(NavigationMethod.Tab);
        }
        else
        {
            Tree.Focus();
        }
    }

    internal void FollowReference(Guid id)
    {
        SelectResource(id);
        Dispatcher.UIThread.Post(() =>
        {
            if (Model.Selected?.Id == id && this.IsAttachedToVisualTree())
            {
                FocusSelection();
            }
        }, DispatcherPriority.Loaded);
    }

    private void OnExpand(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: AssetTreeRow item })
        {
            Model.Toggle(item);
        }
    }

    private void OnDoubleTap(object? sender, TappedEventArgs e)
    {
        if (RowAt(e.Source) is { } row && (e.Source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) is null)
        {
            Model.Activate(row);
            e.Handled = true;
        }
    }

    private void OnTreeKeyDown(object? sender, KeyEventArgs e)
    {
        var rows = sender == Folders && Folders.SelectedItem is AssetTreeRow folder ? [folder] : Rows();
        var row = rows.Length == 1 ? rows[0] : null;
        if (sender == Tree && Model.Thumbnails && e.Key is Key.Left or Key.Right &&
            row?.HasOutputs != true && !(e.Key == Key.Left && row?.ParentAssetId is not null))
        {
            return;
        }
        if (e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta)
        {
            switch (e.Key)
            {
                case Key.C when CanCopy(rows):
                case Key.X when rows.Length > 0 && rows.All(item => item.Movable):
                    Copy(rows, e.Key == Key.X);
                    break;
                case Key.V when Model.CanCreateFolder:
                    Paste(Model.CurrentFolder);
                    break;
                case Key.D when CanCopy(rows):
                    Duplicate(rows);
                    break;
                case Key.F:
                    Filter.Focus();
                    Filter.SelectAll();
                    break;
                default:
                    return;
            }
        }
        else if (e.KeyModifiers == KeyModifiers.None)
        {
            switch (e.Key)
            {
                case Key.Enter when row is not null:
                    Model.Activate(row);
                    break;
                case Key.Right when row is { Expanded: false } && (row.IsFolder || row.HasOutputs):
                case Key.Left when row is { Expanded: true } && (row.IsFolder || row.HasOutputs):
                    Model.Toggle(row);
                    if (row.HasOutputs)
                    {
                        FocusSelection();
                    }
                    break;
                case Key.Right when row is { HasOutputs: true } &&
                    Model.Visible.FirstOrDefault(item => item.ParentId == row.Id) is { } child:
                    Model.Selected = child;
                    FocusSelection();
                    break;
                case Key.Left:
                    Model.SelectParent();
                    if (row?.ParentAssetId is not null)
                    {
                        FocusSelection();
                    }
                    break;
                case Key.F2 when row?.Editable == true:
                    _ = NameAsync(row);
                    break;
                case Key.Delete or Key.Back when Editable(rows) && AssetTreeViewModel.RemovalBlock(rows) is null:
                    _ = RemoveAsync(rows);
                    break;
                case Key.F5:
                    RefreshRequested?.Invoke();
                    break;
                default:
                    return;
            }
        }
        else
        {
            return;
        }
        e.Handled = true;
    }

    private void OnContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        var row = e.TryGetPosition(this, out _) ? RowAt(e.Source) : (sender as ListBox)?.SelectedItem as AssetTreeRow;
        if (row is null || !Tree.SelectedItems!.Contains(row))
        {
            Tree.SelectedItems!.Clear();
            Model.Selected = row;
        }
        var menu = CreateContextMenu();
        if (menu.Items.Count > 0)
        {
            menu.Open(sender as Control ?? Tree);
        }
        e.Handled = true;
    }

    private static bool Editable(AssetTreeRow[] rows) => rows.Length > 0 && rows.All(row => row.Editable);

    private static bool CanCopy(AssetTreeRow[] rows) => rows.Length > 0 &&
        rows.All(row => row.Copyable) &&
        rows.SelectMany(row => row.DescendantsAndSelf()).All(item => item.Origin is not null || item.Copyable);

    private bool CanPaste(Guid destination) => Model.Find(destination) is { IsFolder: true, ReadOnly: false } &&
        clipboard.Length > 0 && clipboard.All(id => Model.Find(id) is { } source &&
            (cut ? source.Editable && Model.CanMove(source, destination) : CanCopy([source])));

    private void Copy(AssetTreeRow[] rows, bool move)
    {
        clipboard = rows.Select(row => row.Id).ToArray();
        cut = move;
    }

    private void Duplicate(AssetTreeRow[] rows)
    {
        if (rows is [{ Timeline: true } timeline])
        {
            NewTimelineRequested?.Invoke(timeline.Id);
        }
        else if (rows is [{ Graph: true } graph])
        {
            CopyGraphRequested?.Invoke(graph.Id);
        }
        else
        {
            CopyRequested?.Invoke(rows, rows[0].ReadOnly ? Model.CurrentFolder :
                rows[0].IsFolder ? rows[0].ParentId!.Value : Model.FolderFor(rows[0]));
        }
    }

    private void Paste(Guid destination)
    {
        if (!CanPaste(destination))
        {
            return;
        }
        var rows = clipboard.Select(Model.Find).OfType<AssetTreeRow>().ToArray();
        if (cut)
        {
            _ = ApplyAsync(() =>
            {
                Model.Move(rows, destination);
                clipboard = [];
            });
        }
        else
        {
            CopyRequested?.Invoke(rows, destination);
        }
    }

    internal static void ShowFile(string? path, bool reveal)
    {
        if (path is null || !Path.Exists(path))
        {
            throw new FileNotFoundException(UiLanguage.Get("Missing"), path);
        }
        var launch = new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true };
        if (reveal && !Directory.Exists(path))
        {
            if (OperatingSystem.IsMacOS())
            {
                launch = new("open") { ArgumentList = { "-R", path } };
            }
            else if (OperatingSystem.IsWindows())
            {
                launch = new("explorer.exe") { ArgumentList = { "/select,", path } };
            }
            else
            {
                launch.FileName = Path.GetDirectoryName(path);
            }
        }
        using var process = System.Diagnostics.Process.Start(launch);
    }

    private async Task CopyPathAsync(IEnumerable<AssetTreeRow> rows)
    {
        if (Owner.Clipboard is { } system)
        {
            await system.SetTextAsync(string.Join(Environment.NewLine, rows.Select(row => row.FilePath)));
        }
    }

    private async Task NameAsync(AssetTreeRow? row)
    {
        var parent = Model.CurrentFolder;
        var input = new TextBox
        {
            Text = row?.Name ?? "", PlaceholderText = UiLanguage.Get(row is null ? "AssetFolderName" : "AssetNewName")
        };
        var message = Label("", 12);
        message.Foreground = Brush.Parse("#F7AF83");
        message.IsVisible = false;
        var actions = Row();
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        var dialog = Dialog(UiLanguage.Get(row is null ? "NewFolder" : "RenameAsset"), Column(input, message, actions), 360);
        var cancel = Button(UiLanguage.Get("Cancel"), () => dialog.Close());
        cancel.IsCancel = true;
        var submit = Button(UiLanguage.Get("Ok"), () =>
        {
            try
            {
                var name = input.Text?.Trim() ?? "";
                if (row is null)
                {
                    Model.CreateFolder(parent, name);
                }
                else
                {
                    Model.Rename(row, name);
                }
                dialog.Close();
            }
            catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
            {
                message.Text = error.Message;
                message.IsVisible = true;
                input.Focus();
            }
        }, true);
        submit.IsDefault = true;
        actions.Children.AddRange([cancel, submit]);
        dialog.Opened += (_, _) =>
        {
            input.Focus();
            input.SelectAll();
        };
        await dialog.ShowDialog(Owner);
        RevealSelection();
    }

    private async Task MoveAsync(AssetTreeRow[] rows)
    {
        if (!Editable(rows))
        {
            return;
        }
        var choices = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var (id, path) in Model.Destinations(rows))
        {
            choices.Items.Add(new ComboBoxItem { Content = path, Tag = id });
        }
        choices.SelectedIndex = 0;
        var actions = Row();
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        var dialog = Dialog(UiLanguage.Get("MoveAsset"), Column(Label(SelectionName(rows)), choices, actions), 380);
        actions.Children.Add(Button(UiLanguage.Get("Cancel"), () => dialog.Close(false)));
        actions.Children.Add(Button(UiLanguage.Get("AssetMoveConfirm"), () => dialog.Close(true), true));
        if (await dialog.ShowDialog<bool>(Owner) && choices.SelectedItem is ComboBoxItem { Tag: Guid target })
        {
            await ApplyAsync(() => Model.Move(rows, target));
        }
    }

    private static string SelectionName(AssetTreeRow[] rows) =>
        rows.Length == 1 ? rows[0].Name : UiLanguage.Format("AssetItems", rows.Length);

    private async Task RemoveAsync(AssetTreeRow[] rows, bool promote = false)
    {
        if (!Editable(rows))
        {
            return;
        }
        var all = rows.SelectMany(row => row.DescendantsAndSelf()).ToArray();
        var hint = promote ? UiLanguage.Get("AssetRemoveFolderHint") :
            UiLanguage.Format("ProjectDeleteImpact", all.Count(row => !row.IsFolder), all.Count(row => row.IsFolder));
        var message = UiLanguage.Format("AssetConfirmRemove", SelectionName(rows), hint);
        if (await Choose(Owner, UiLanguage.Get("RemoveAsset"), message, UiLanguage.Get("Remove"), UiLanguage.Get("Cancel")) == 1)
        {
            await ApplyAsync(() =>
            {
                if (rows.Any(row => Model.Find(row.Id) != row))
                {
                    throw new InvalidDataException(UiLanguage.Get("RefreshFilesFirst"));
                }
                if (promote)
                {
                    Model.Remove(rows.Single());
                }
                else
                {
                    RemovalRequested?.Invoke(Model.RemoveSelection(rows));
                }
            });
        }
    }

    private async Task ApplyAsync(Action action)
    {
        try
        {
            action();
            RevealSelection();
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            await Choose(Owner, UiLanguage.Get("ActionFailed"), error.Message, UiLanguage.Get("Ok"));
        }
    }

    private void OnFileZoom(object? sender, PointerWheelEventArgs e)
    {
        if (!Model.TwoColumns || (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) == 0 || e.Delta.Y == 0)
        {
            return;
        }
        var slider = ThumbnailScale;
        var steps = Math.Sign(e.Delta.Y) * Math.Max(1, Math.Round(Math.Abs(e.Delta.Y)));
        slider.SetCurrentValue(Slider.ValueProperty,
            Math.Clamp(slider.Value + steps * slider.SmallChange, slider.Minimum, slider.Maximum));
        e.Handled = true;
    }

    private void KeepVisibleOnZoom()
    {
        // Prefer a visible selection or ping. An offscreen selection should not pull the user back.
        var viewport = new Rect(Tree.Bounds.Size);
        var anchor = Tree.GetRealizedContainers().OfType<ListBoxItem>()
            .Where(item => item.TranslatePoint(new Rect(item.Bounds.Size).Center, Tree) is { } point && viewport.Contains(point))
            .OrderByDescending(item => item.DataContext == pinged)
            .ThenByDescending(item => item.IsSelected)
            .ThenBy(item => item.Bounds.Y)
            .ThenBy(item => item.Bounds.X)
            .FirstOrDefault()?.DataContext as AssetTreeRow;
        if (anchor is not null)
        {
            Dispatcher.UIThread.Post(() => Tree.ScrollIntoView(anchor), DispatcherPriority.Loaded);
        }
    }

    private void RevealSelection()
    {
        if (Model.Selected is { } current)
        {
            Tree.ScrollIntoView(current);
        }
    }
}
