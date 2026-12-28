using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using VisualMusic.Core.Graph;
using VisualMusic.Desktop.Workbench;
using VisualMusic.Graph;
using static VisualMusic.Desktop.Studio.StudioUi;

namespace VisualMusic.Desktop.Assets;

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
                Header = UiLanguage.Translate(NodeCatalog.Kinds[kind]),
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
                Icon = WorkbenchIcon.Create(icon), Header = UiLanguage.Translate(label), Command = new RelayCommand(action), IsEnabled = enabled
            });
        }

        if (Model.InTimelines)
        {
            Add("Timeline", "新建时间轴…", () => NewTimelineRequested?.Invoke(null));
            if (row is { Timeline: true })
            {
                Add("Open", "打开时间轴", () => Model.Activate(row));
                Add("Copy", "复制时间轴…", () => NewTimelineRequested?.Invoke(row.Id));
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
            Add("Open", "打开特效图", () => Model.Activate(row));
        }
        if (row is { Graph: true })
        {
            Add("Copy", row.ReadOnly ? "复制到工程…" : "复制图…", () => CopyGraphRequested?.Invoke(row.Id));
        }
        if (Model.InGraphs)
        {
            Add("Graph", "新建子图…", () => NewEffectRequested?.Invoke(GraphKind.Subgraph));
            if (row is { Graph: true })
            {
                Add("Open", "打开子图", () => Model.Activate(row));
                Add("Add", "添加到节点图", () => InsertGraphRequested?.Invoke(row.Id), Model.HasEditableGraph);
            }
        }
        if (row?.Script == true)
        {
            Add("Code", "编辑脚本", () => Model.Activate(row));
            Add("Graph", "添加到节点图", () => InsertScriptRequested?.Invoke(row.Id), row.CanInsert && Model.HasEditableGraph);
            Add("Export", "导出脚本…", () => ExportScriptRequested?.Invoke(row.Id));
        }
        if (Model.InScripts)
        {
            var create = new MenuItem { Header = UiLanguage.Get("NewScript"), Icon = WorkbenchIcon.Create("New") };
            foreach (var option in ScriptOptions())
            {
                create.Items.Add(option);
            }
            menu.Items.Add(create);
            Add("Import", "导入脚本…", () => ImportScriptRequested?.Invoke());
            Add("Code", "在 IDE 中打开脚本工程", () => OpenProjectRequested?.Invoke());
        }
        if (row?.IsFolder == true || row is null)
        {
            if (Model.CanCreateFolder)
            {
                Add("FolderAdd", "新建子目录…", () => _ = NameAsync(null));
            }
            if (row?.ReadOnly != true && !Model.InScripts && !Model.InTimelines && !Model.InGraphs && !Model.InEffects)
            {
                Add("Import", "导入素材…", () => ImportRequested?.Invoke());
            }
        }
        if (row?.Asset is not null)
        {
            if (row.Asset.Kind == Core.Projects.AssetKind.Audio)
            {
                Add("Star", "设为主音轨", Model.SetMaster, Model.CanSetMaster);
            }
            Add("Relink", "重新定位…", () => RelinkRequested?.Invoke());
        }
        if (Model.CanRename)
        {
            Add("Edit", "重命名…", () => _ = NameAsync(row));
            Add("Move", "移动到目录…", () => _ = MoveAsync(), Model.CanMoveSelection);
        }
        if (Model.CanRemove)
        {
            Add("Remove", row!.IsFolder ? "移除目录…" : "从工程移除…", () => _ = RemoveAsync());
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
        var input = new TextBox { Text = row?.Name ?? "", PlaceholderText = row is null ? "目录名称" : "新名称" };
        var message = Label("", 12);
        message.Foreground = Brush.Parse("#F7AF83");
        message.IsVisible = false;
        var actions = Row();
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        var dialog = Dialog(row is null ? "新建子目录" : "重命名", Column(input, message, actions), 360);
        var cancel = Button("取消", () => dialog.Close());
        cancel.IsCancel = true;
        var submit = Button("确定", () =>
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
        var dialog = Dialog("移动到目录", Column(Label(row.Name), choices, actions), 380);
        actions.Children.Add(Button("取消", () => dialog.Close(false)));
        actions.Children.Add(Button("移动", () => dialog.Close(true), true));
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
        var message = row.IsFolder ? "子目录及素材将保留并移至上一级。" :
            row.Linked ? "解除链接后磁盘上的文件将保留。" : "工程内的文件将移至废纸篓。";
        if (await Choose(Owner, "从工程移除", $"移除「{row.Name}」？{message}", "移除", "取消") == 1)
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
            await Choose(Owner, "操作未完成", error.Message, "确定");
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
