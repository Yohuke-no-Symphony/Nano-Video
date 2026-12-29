using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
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
        var panel = window.GetVisualDescendants().OfType<PreviewPanel>().Single();
        var model = (PlaybackViewModel)panel.DataContext!;
        var button = panel.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PreviewQuality");
        var flyout = (MenuFlyout)button.Flyout!;
        if (model.Quality != PreviewQuality.Full)
        {
            throw new InvalidOperationException("Fresh preferences should start at full resolution.");
        }
        foreach (var (language, quality) in new[]
        {
            ("zh-CN", PreviewQuality.Half), ("en-US", PreviewQuality.Quarter), ("ja-JP", PreviewQuality.Full)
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
            using var bitmap = new RenderTargetBitmap(PixelSize.FromSize(popup.Bounds.Size, 2), new(192, 192));
            bitmap.Render(popup);
            using (var output = File.Open(Path.Combine(directory, $"quality-{language}.png"), FileMode.CreateNew))
            {
                bitmap.Save(output, PngBitmapEncoderOptions.Default);
            }
            entry.Focus(NavigationMethod.Directional);
            entry.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            await Task.Delay(110, token);
            if (model.Quality != quality || flyout.IsOpen || studio.SourceMonitor.Quality != quality ||
                new StudioHost(host.DirectoryPath).Settings.PreviewQuality != quality.ToString())
            {
                throw new InvalidOperationException($"Preview quality selection did not persist: {quality}");
            }
            Console.WriteLine($"{language} {panel.Bounds.Width} {quality} {button.Content}");
        }
    }
}
