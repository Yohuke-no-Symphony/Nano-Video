using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Threading;
using NanoVideo.Desktop.CodeEditing;
using NanoVideo.Desktop.Studio;

namespace NanoVideo.Desktop.Workbench;

internal sealed partial class McpSettingsView : UserControl
{
    private readonly DispatcherTimer refresh = new() { Interval = TimeSpan.FromSeconds(4) };
    private McpSettingsViewModel Model => (McpSettingsViewModel)DataContext!;
    private double initialHeight;

    public McpSettingsView()
    {
        InitializeComponent();
        WorkbenchTheme.Watch(this, () => CodeUi.Refresh(RequirementsEditor));
        ResizeHandle.DragStarted += (_, _) => initialHeight = EditorBorder.Height;
        ResizeHandle.DragDelta += (_, args) => Resize(initialHeight + args.Vector.Y);
        RequirementsEditor.TextChanged += (_, _) =>
        {
            if (DataContext is McpSettingsViewModel model && model.Requirements != RequirementsEditor.Text)
            {
                model.Requirements = RequirementsEditor.Text;
            }
        };
        refresh.Tick += async (_, _) =>
        {
            if (!Model.NeedsFlush && !Model.HasError)
            {
                await Model.EnsureReadyAsync();
            }
        };
        AttachedToVisualTree += async (_, _) =>
        {
            Model.PropertyChanged += OnChanged;
            UiLanguage.Changed += Model.RefreshLabels;
            refresh.Start();
            await Model.EnsureReadyAsync();
            UpdateText();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            refresh.Stop();
            Model.PropertyChanged -= OnChanged;
            UiLanguage.Changed -= Model.RefreshLabels;
        };
    }

    internal void Initialize(McpSettingsViewModel model, Window owner)
    {
        DataContext = model;
        model.ConfirmReplacement = async (path, _) => await StudioUi.Choose(owner, UiLanguage.Get("Settings.McpUpdateSkill"),
            UiLanguage.Format("Settings.McpReplaceSkill", path), UiLanguage.Get("Cancel"),
            UiLanguage.Get("Settings.McpUpdateSkill")) == 2;
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Model.Requirements))
        {
            UpdateText();
        }
    }

    private void UpdateText()
    {
        if (RequirementsEditor.Text != Model.Requirements)
        {
            RequirementsEditor.Text = Model.Requirements;
        }
    }

    private void Resize(double height) => EditorBorder.Height = Math.Max(EditorBorder.MinHeight, height);

    private void OnResizeKey(object? sender, KeyEventArgs e)
    {
        if (e.Key is Key.Up or Key.Down)
        {
            Resize(EditorBorder.Height + (e.Key == Key.Up ? -16 : 16));
            e.Handled = true;
        }
    }

    private async void OnEnable(object? sender, RoutedEventArgs e) => await Model.FlushAsync(ServiceSwitch.IsChecked == true);

    private async void OnPortKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await Model.FlushAsync();
        }
    }

    private async void OnPortLostFocus(object? sender, RoutedEventArgs e)
    {
        if (Model.Dirty)
        {
            await Model.FlushAsync();
        }
    }

    private async void OnDetect(object? sender, RoutedEventArgs e) => await Model.RefreshAsync();
    private async void OnReload(object? sender, RoutedEventArgs e) => await Model.RefreshAsync(discard: true);
    private void OnDiscard(object? sender, RoutedEventArgs e) => Model.Discard();
    private async void OnKeep(object? sender, RoutedEventArgs e) => await Model.FlushAsync(keepDraft: true);

    private async void OnRetry(object? sender, RoutedEventArgs e)
    {
        if (await Model.FlushAsync())
        {
            await Model.RefreshAsync();
        }
    }

    private async void OnCopy(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(Model.Endpoint);
        }
    }

    private void OnMore(object? sender, RoutedEventArgs e)
    {
        var button = (Button)sender!;
        var row = (McpHarnessRow)button.DataContext!;
        var menu = new ContextMenu();
        menu.Items.Add(new MenuItem
        {
            Header = UiLanguage.Get("Settings.McpRevoke"), Command = row.Revoke,
            CommandParameter = row, Icon = WorkbenchMenu.Icon("Remove")
        });
        menu.Open(button);
    }
}
