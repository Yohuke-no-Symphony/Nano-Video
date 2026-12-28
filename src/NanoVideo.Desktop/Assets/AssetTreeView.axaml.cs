using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Core.Graph;
using NanoVideo.Desktop.Workbench;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Assets;

public sealed partial class AssetTreeView : UserControl
{
    internal AssetTreeViewModel Model { get; } = new();
    internal event Action? ImportRequested;
    internal event Action<Guid?>? NewTimelineRequested;
    internal event Action<GraphKind>? NewEffectRequested;
    internal event Action<Guid>? CopyGraphRequested;
    internal event Action<string[], Guid?>? FilesDropped;
    internal event Action<Guid>? InsertGraphRequested;
    internal event Action? RefreshRequested;
    internal event Action? CollectRequested;
    internal event Action? RelinkRequested;
    internal event Action<string, Guid>? CreateScriptRequested;
    internal event Action<Guid>? InsertScriptRequested;
    internal event Action<Guid>? DeleteScriptRequested;
    internal event Action<Guid>? ExportScriptRequested;
    internal event Action? ImportScriptRequested;
    internal event Action? OpenProjectRequested;
    private Window Owner => (Window)TopLevel.GetTopLevel(this)!;

    public AssetTreeView()
    {
        DataContext = Model;
        InitializeComponent();
        InitializeDrag();
        AttachedToVisualTree += (_, _) =>
        {
            RefreshMenus();
            UiLanguage.Changed += RefreshMenus;
        };
        DetachedFromVisualTree += (_, _) => UiLanguage.Changed -= RefreshMenus;
    }

    private void RefreshMenus()
    {
        var menu = new MenuFlyout();
        foreach (var option in ScriptOptions())
        {
            menu.Items.Add(option);
        }
        NewScriptButton.Flyout = menu;
        var effects = new MenuFlyout();
        foreach (var option in EffectOptions())
        {
            effects.Items.Add(option);
        }
        NewEffectButton.Flyout = effects;
    }

    internal void SelectScript(Guid id)
    {
        Model.SelectScript(id);
        RevealSelection();
    }

    private IEnumerable<MenuItem> EffectOptions()
    {
        foreach (var (kind, label) in new[]
        {
            (GraphKind.Generator, "NewGenerator"), (GraphKind.Filter, "NewFilter"),
            (GraphKind.Transition, "NewTransition")
        })
        {
            yield return new MenuItem
            {
                Icon = WorkbenchIcon.Create("Effect"),
                Header = UiLanguage.Get(label),
                Command = new RelayCommand(() => NewEffectRequested?.Invoke(kind))
            };
        }
    }

    private IEnumerable<MenuItem> ScriptOptions()
    {
        foreach (var kind in new[] { "Code", "Draw", "Shader" })
        {
            yield return new MenuItem
            {
                Icon = WorkbenchIcon.Create(kind == "Shader" ? "Shader" : "Code"),
                Header = UiLanguage.Get(kind + "Item"),
                Command = new RelayCommand(() => CreateScriptRequested?.Invoke(kind, Model.ScriptFolder))
            };
        }
    }

    private static AssetTreeRow? RowAt(object? source) =>
        (source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext as AssetTreeRow;

    private void OnNewTimeline(object? sender, RoutedEventArgs e) => NewTimelineRequested?.Invoke(null);
    private void OnNewGraph(object? sender, RoutedEventArgs e) => NewEffectRequested?.Invoke(GraphKind.Subgraph);
    private void OnRefresh(object? sender, RoutedEventArgs e) => RefreshRequested?.Invoke();
    private void OnImport(object? sender, RoutedEventArgs e) => ImportRequested?.Invoke();
    private void OnImportScript(object? sender, RoutedEventArgs e) => ImportScriptRequested?.Invoke();
    private void OnCollect(object? sender, RoutedEventArgs e) => CollectRequested?.Invoke();
    private void OnRelink(object? sender, RoutedEventArgs e) => RelinkRequested?.Invoke();
    private void OnClear(object? sender, RoutedEventArgs e) => Model.Search = null;
    private void OnInsertScript(object? sender, RoutedEventArgs e)
    {
        if (Model.Selected is { Script: true } row)
        {
            InsertScriptRequested?.Invoke(row.Id);
        }
    }
    private void OnCreate(object? sender, RoutedEventArgs e) => _ = NameAsync(null);
    private void OnRename(object? sender, RoutedEventArgs e) => _ = NameAsync(Model.Selected);
    private void OnMove(object? sender, RoutedEventArgs e) => _ = MoveAsync();
    private void OnRemove(object? sender, RoutedEventArgs e) => _ = RemoveAsync();
    private void OnMaster(object? sender, RoutedEventArgs e) => Model.SetMaster();

    private void OnExpand(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: AssetTreeRow item })
        {
            Model.Activate(item);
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
        if (Model.Selected is not { } row || e.KeyModifiers != KeyModifiers.None)
        {
            return;
        }
        switch (e.Key)
        {
            case Key.Enter:
            case Key.Right when row.IsFolder && !row.Expanded:
            case Key.Left when row.IsFolder && row.Expanded:
                Model.Activate(row);
                break;
            case Key.Left:
                Model.SelectParent();
                break;
            case Key.F2 when Model.CanRename:
                _ = NameAsync(row);
                break;
            case Key.Delete or Key.Back when Model.CanRemove:
                _ = RemoveAsync();
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private void OnContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        var row = RowAt(e.Source) ?? Model.Selected;
        Model.Selected = row;
        CreateContextMenu().Open(Tree);
        e.Handled = true;
    }

    internal ContextMenu CreateContextMenu()
    {
        var row = Model.Selected;
        var menu = new ContextMenu();
        void Add(string icon, string label, Action action, bool enabled = true)
        {
            menu.Items.Add(new MenuItem
            {
                Icon = WorkbenchIcon.Create(icon), Header = label, Command = new RelayCommand(action), IsEnabled = enabled
            });
        }

        if (Model.InTimelines)
        {
            Add("Timeline", UiLanguage.Get("NewTimeline"), () => NewTimelineRequested?.Invoke(null));
            if (row is { Timeline: true })
            {
                Add("Open", UiLanguage.Get("OpenTimeline"), () => Model.Activate(row));
                Add("Copy", UiLanguage.Get("DuplicateTimelineLabel"), () => NewTimelineRequested?.Invoke(row.Id));
            }
        }
        if (Model.InEffects)
        {
            foreach (var option in EffectOptions())
            {
                menu.Items.Add(option);
            }
        }
        if (row is { IsEffectGraph: true })
        {
            Add("Open", UiLanguage.Get("OpenEffect"), () => Model.Activate(row));
        }
        if (row is { Graph: true })
        {
            Add("Copy", UiLanguage.Get(row.ReadOnly ? "CopyPreset" : "DuplicateEffect"), () => CopyGraphRequested?.Invoke(row.Id));
        }
        if (Model.InGraphs)
        {
            Add("Graph", UiLanguage.Get("CreateGraph"), () => NewEffectRequested?.Invoke(GraphKind.Subgraph));
            if (row is { Graph: true })
            {
                Add("Open", UiLanguage.Get("OpenGraph"), () => Model.Activate(row));
                Add("Add", UiLanguage.Get("AddToGraph"), () => InsertGraphRequested?.Invoke(row.Id), Model.HasEditableGraph);
            }
        }
        if (row?.Script == true)
        {
            Add("Code", UiLanguage.Get("EditScript"), () => Model.Activate(row));
            Add("Graph", UiLanguage.Get("AddToGraph"), () => InsertScriptRequested?.Invoke(row.Id), row.CanInsert && Model.HasEditableGraph);
            Add("Export", UiLanguage.Get("ExportScriptItem"), () => ExportScriptRequested?.Invoke(row.Id));
        }
        if (Model.InScripts)
        {
            var create = new MenuItem { Header = UiLanguage.Get("NewScript"), Icon = WorkbenchIcon.Create("New") };
            foreach (var option in ScriptOptions())
            {
                create.Items.Add(option);
            }
            menu.Items.Add(create);
            Add("Import", UiLanguage.Get("ImportScript"), () => ImportScriptRequested?.Invoke());
            Add("Code", UiLanguage.Get("OpenIde"), () => OpenProjectRequested?.Invoke());
        }
        if (row?.IsFolder == true || row is null)
        {
            if (Model.CanCreateFolder)
            {
                Add("FolderAdd", UiLanguage.Get("CreateFolder"), () => _ = NameAsync(null));
            }
            if (row?.ReadOnly != true && !Model.InScripts && !Model.InTimelines && !Model.InGraphs && !Model.InEffects)
            {
                Add("Import", UiLanguage.Get("Import"), () => ImportRequested?.Invoke());
            }
        }
        if (row?.Asset is not null)
        {
            if (row.Asset.Kind == Core.Projects.AssetKind.Audio)
            {
                Add("Star", UiLanguage.Get("SetMaster"), Model.SetMaster, Model.CanSetMaster);
            }
            Add("Relink", UiLanguage.Get("Relink"), () => RelinkRequested?.Invoke());
        }
        if (Model.CanRename)
        {
            Add("Edit", UiLanguage.Get("Rename"), () => _ = NameAsync(row));
            Add("Move", UiLanguage.Get("Move"), () => _ = MoveAsync(), Model.CanMoveSelection);
        }
        if (Model.CanRemove)
        {
            Add("Remove", UiLanguage.Get(row!.IsFolder ? "RemoveFolder" : "RemoveProject"), () => _ = RemoveAsync());
        }
        else if (row?.Script == true)
        {
            Add("Link", UiLanguage.Format("ScriptRefs", row.References), () => { }, false);
        }
        return menu;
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
            catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException)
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

    private async Task MoveAsync()
    {
        if (Model.Selected is not { } row || !Model.CanMoveSelection)
        {
            return;
        }
        var choices = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var (id, path) in Model.Destinations(row))
        {
            choices.Items.Add(new ComboBoxItem { Content = path, Tag = id });
        }
        choices.SelectedIndex = 0;
        var actions = Row();
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        var dialog = Dialog(UiLanguage.Get("MoveAsset"), Column(Label(row.Name), choices, actions), 380);
        actions.Children.Add(Button(UiLanguage.Get("Cancel"), () => dialog.Close(false)));
        actions.Children.Add(Button(UiLanguage.Get("AssetMoveConfirm"), () => dialog.Close(true), true));
        if (await dialog.ShowDialog<bool>(Owner) && choices.SelectedItem is ComboBoxItem { Tag: Guid target })
        {
            await ApplyAsync(() => Model.Move(row, target));
        }
    }

    private async Task RemoveAsync()
    {
        if (!Model.CanRemove || Model.Selected is not { } row)
        {
            return;
        }
        var hint = UiLanguage.Get(row.IsFolder ? "AssetRemoveFolderHint" : row.Linked ? "AssetUnlinkHint" : "AssetRemoveFileHint");
        var message = UiLanguage.Format("AssetConfirmRemove", row.Name, hint);
        if (await Choose(Owner, UiLanguage.Get("RemoveAsset"), message, UiLanguage.Get("Remove"), UiLanguage.Get("Cancel")) == 1)
        {
            if (row.Script)
            {
                DeleteScriptRequested?.Invoke(row.Id);
                return;
            }
            await ApplyAsync(() => Model.Remove(row));
        }
    }

    private async Task ApplyAsync(Action action)
    {
        try
        {
            action();
            RevealSelection();
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException)
        {
            await Choose(Owner, UiLanguage.Get("ActionFailed"), error.Message, UiLanguage.Get("Ok"));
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
