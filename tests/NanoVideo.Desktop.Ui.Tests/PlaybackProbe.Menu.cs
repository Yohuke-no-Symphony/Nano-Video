using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Dock.Avalonia.Controls;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Views;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

internal static partial class PlaybackProbe
{
    private static async Task VerifyMenuAsync(MainWindow window, StudioController studio, StudioHost host,
        string directory, CancellationToken token)
    {
        Directory.CreateDirectory(directory);
        var panel = (PreviewPanel)window.Workbench.Tools.Single(tool => tool.Panel == WorkbenchPanel.Preview).Body.Content!;
        var model = (PlaybackViewModel)panel.DataContext!;
        var button = panel.Header.QualityButton;
        var flyout = (MenuFlyout)button.Flyout!;
        if (model.Quality != PreviewQuality.Full || model.PreviewFrameRate != 0)
        {
            throw new InvalidOperationException("Fresh preferences should start at full resolution and timeline fps.");
        }
        foreach (var (language, quality, fps) in new[]
        {
            ("zh-CN", PreviewQuality.Half, 30), ("en-US", PreviewQuality.Quarter, 24), ("ja-JP", PreviewQuality.Full, 0)
        })
        {
            UiLanguage.Use(language);
            window.Width = language == "en-US" ? 1030 : 1512;
            await Task.Delay(120, token);
            flyout.ShowAt(button);
            await Task.Delay(200, token);
            var rows = flyout.Items.OfType<MenuItem>().ToArray();
            var entry = rows.Single(row => Equals(row.Tag, quality));
            if (!flyout.IsOpen || rows.Length != 4 || TopLevel.GetTopLevel(entry) is not { } popup ||
                rows.Any(row => !row.IsEffectivelyVisible || row.Bounds.Width < 30 || row.Bounds.Height < 10))
            {
                throw new InvalidOperationException("Preview quality choices are not visible.");
            }
            CaptureVisual(popup, Path.Combine(directory, $"quality-{language}.png"));
            ConfirmChoice(entry);
            await Task.Delay(110, token);
            if (model.Quality != quality || flyout.IsOpen || studio.SourceMonitor.Quality != quality ||
                new StudioHost(host.DirectoryPath).Settings.PreviewQuality != quality.ToString())
            {
                throw new InvalidOperationException($"Preview quality selection did not persist: {quality}");
            }
            await SelectFrameRateAsync(panel, fps, token, Path.Combine(directory, $"fps-{language}.png"));
            var grip = panel.Header.GetVisualAncestors().OfType<Grid>().Single(grid => grid.Name == "PART_Grip");
            CaptureVisual(grip, Path.Combine(directory, $"header-{language}.png"));
            var toolbar = window.GetVisualDescendants().OfType<LayerToolbar>().Single();
            CaptureVisual(toolbar.FindAncestorOfType<ToolDockControl>()!, Path.Combine(directory, $"layers-{language}.png"));
            panel.PreviewVolume.Value = 0.65;
            panel.PreviewMute.IsChecked = language == "en-US";
            await Task.Delay(100, token);
            if (model.Audio.OutputVolume != (language == "en-US" ? 0 : 0.65))
            {
                throw new InvalidOperationException("Preview volume and mute state did not reach the playback model.");
            }
            CaptureVisual(panel.GetVisualDescendants().OfType<TransportBar>().Single(),
                Path.Combine(directory, $"toolbar-{language}.png"));
            var settings = new StudioHost(host.DirectoryPath).Settings;
            if (settings.PreviewFrameRate != fps || settings.PreviewQuality != quality.ToString() || model.Quality != quality)
            {
                throw new InvalidOperationException($"Preview preferences did not persist independently: {quality}, {fps}.");
            }
            Console.WriteLine($"{language} {panel.Bounds.Width} {quality} {button.Content} fps={fps}");
        }
        await VerifyPipelinePageAsync(window, host, panel, directory, token);
    }

    private static async Task VerifyPipelinePageAsync(MainWindow window, StudioHost host, PreviewPanel panel,
        string directory, CancellationToken token)
    {
        var view = panel.GetVisualDescendants().OfType<SkiaFrameView>().Single();
        var original = await CurrentBudget();
        foreach (var (language, limit) in new[] { ("zh-CN", 2048), ("en-US", PreviewGpuCache.MaximumMiB), ("ja-JP", 0) })
        {
            UiLanguage.Use(language);
            var dialog = new PreferencesWindow(host, window.Commands);
            try
            {
                dialog.Show(window);
                dialog.Pages.SelectedItem = dialog.RenderPipelineTab;
                await Task.Delay(180, token);
                if (language == "zh-CN")
                {
                    CaptureVisual(dialog, Path.Combine(directory, "pipeline-auto.png"));
                }
                var requested = Math.Min(limit, PreviewGpuCache.MaximumMiB);
                dialog.GpuCacheModeSelector.SelectedIndex = requested == 0 ? 0 : 1;
                if (requested > 0)
                {
                    dialog.GpuCacheSize.Value = requested;
                }
                await Task.Delay(180, token);
                CaptureVisual(dialog, Path.Combine(directory, $"pipeline-{language}.png"));
                if (requested == PreviewGpuCache.MaximumMiB)
                {
                    dialog.Width = dialog.MinWidth;
                    await Task.Delay(180, token);
                    CaptureVisual(dialog, Path.Combine(directory, $"pipeline-narrow-{language}.png"));
                }
                var info = dialog.CacheSection.Info;
                info.Focus(NavigationMethod.Tab);
                info.RaiseEvent(new(Button.ClickEvent));
                await Task.Delay(150, token);
                if (!ToolTip.GetIsOpen(info) || ToolTip.GetTip(info) is not TextBlock hint ||
                    hint.Text != dialog.CacheSection.Hint || hint.FindAncestorOfType<ToolTip>() is not { } tip)
                {
                    throw new InvalidOperationException("The cache help did not open with the active mode's description.");
                }
                CaptureVisual(tip, Path.Combine(directory, $"pipeline-help-{language}.png"));
                ToolTip.SetIsOpen(info, false);
                dialog.ApplyButton.RaiseEvent(new(Button.ClickEvent));
                if (dialog.IsVisible || view.GpuCacheMiB != requested ||
                    new StudioHost(host.DirectoryPath).Settings.PreviewGpuCacheMiB != requested)
                {
                    throw new InvalidOperationException($"Cache setting did not persist: {requested} MiB.");
                }
                var actual = await CurrentBudget();
                if (actual is not null && actual != (requested > 0 ? requested * 1048576L : original))
                {
                    throw new InvalidOperationException($"Unexpected GPU budget: {actual} for {requested} MiB.");
                }
                Console.WriteLine($"GPU cache · {language} · {requested} MiB · applied {actual} bytes");
            }
            finally
            {
                if (dialog.IsVisible)
                {
                    dialog.Close();
                }
            }
        }

        async Task<long?> CurrentBudget()
        {
            var done = new TaskCompletionSource<long?>(TaskCreationOptions.RunContinuationsAsynchronously);
            view.Present(new(3840, 2160), (canvas, context) => done.TrySetResult(context?.GetResourceCacheLimit()));
            return await done.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
        }
    }

    private static async Task SelectFrameRateAsync(PreviewPanel panel, int fps, CancellationToken token,
        string? image = null, Action? beforeSelection = null)
    {
        var model = (PlaybackViewModel)panel.DataContext!;
        var button = panel.Header.PreviewFrameRate;
        if (!button.IsEffectivelyVisible || !button.IsEffectivelyEnabled || button.Bounds.Width <= 0 ||
            button.Flyout is not MenuFlyout flyout)
        {
            throw new InvalidOperationException("The preview frame rate button is unavailable.");
        }
        flyout.ShowAt(button);
        await Task.Delay(200, token);
        var rows = flyout.Items.OfType<MenuItem>().ToArray();
        if (!flyout.IsOpen || !rows.Select(row => row.Tag).SequenceEqual(PREVIEW_RATES.Cast<object>()) ||
            rows.Any(row => !row.IsEffectivelyVisible || row.Bounds.Width < 30 || row.Bounds.Height < 10))
        {
            throw new InvalidOperationException("Preview frame rate choices are missing or hidden.");
        }
        var entry = rows.Single(row => Equals(row.Tag, fps));
        if (image is not null)
        {
            CaptureVisual(TopLevel.GetTopLevel(entry) ?? throw new InvalidOperationException("Missing frame rate popup."), image);
        }
        beforeSelection?.Invoke();
        ConfirmChoice(entry);
        await Task.Delay(110, token);
        if (model.PreviewFrameRate != fps || flyout.IsOpen)
        {
            throw new InvalidOperationException($"Selecting {fps} fps left {model.PreviewFrameRate} fps active.");
        }
    }

    private static void ConfirmChoice(MenuItem entry)
    {
        entry.Focus(NavigationMethod.Directional);
        entry.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
    }

    private static void CaptureVisual(Visual visual, string path)
    {
        using var bitmap = new RenderTargetBitmap(PixelSize.FromSize(visual.Bounds.Size, 2), new(192, 192));
        bitmap.Render(visual);
        using var output = File.Open(path, FileMode.CreateNew);
        bitmap.Save(output, PngBitmapEncoderOptions.Default);
    }
}
