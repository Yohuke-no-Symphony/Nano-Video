using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Startup;
using NanoVideo.Desktop.Views;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

internal static class WindowHeaderAssertions
{
    internal static void Check(Window window)
    {
        window.UpdateLayout();
        Assert.True(window.ExtendClientAreaToDecorationsHint);
        var header = Assert.Single(window.GetVisualDescendants().OfType<WindowHeader>());
        var text = header.Caption;
        Assert.Equal(window.Title ?? "", text.Text ?? "");
        var caption = header.TitleBar;
        if (window is MainWindow main)
        {
            Assert.Contains(main.MenuBar, caption.GetVisualDescendants());
            Assert.Contains(main.QuickActions, caption.GetVisualDescendants());
            Assert.DoesNotContain(main.TaskCenter, caption.GetVisualDescendants());
        }
        if (window is WelcomeWindow welcome)
        {
            Assert.Contains(welcome.Filter, header.GetVisualDescendants());
        }
        if (window is AssetSelectionWindow picker)
        {
            Assert.Contains(picker.Search, header.GetVisualDescendants());
        }
        var point = caption.TranslatePoint(default, window)!.Value;
        var origin = text.TranslatePoint(default, window)!.Value;
        var left = point.X + caption.ColumnDefinitions[0].ActualWidth;
        var right = left + caption.ColumnDefinitions[1].ActualWidth;
        Assert.True(caption.Bounds.Width > 0 && caption.Bounds.Height > 0);
        if (text.Bounds.Width > 0)
        {
            Assert.True(origin.X >= left - 1 && origin.X + text.Bounds.Width <= right + 1);
            var middle = window.Bounds.Width / 2;
            var clearance = Math.Min(middle - left, right - middle);
            if (clearance >= text.Bounds.Width / 2)
            {
                Assert.InRange(Math.Abs(origin.X + text.Bounds.Width / 2 - middle), 0, 1);
            }
        }
        if (OperatingSystem.IsWindows())
        {
            Assert.True(window.Bounds.Width - point.X - caption.Bounds.Width >= WindowsCaption.Measure(window) - 1);
            if (window.TryGetPlatformHandle() is { HandleDescriptor: "HWND" } && window.WindowState != WindowState.FullScreen)
            {
                var decorations = Assert.Single(window.GetVisualParent()!.GetLogicalChildren().OfType<WindowDrawnDecorations>());
                var overlay = Assert.IsAssignableFrom<Control>(decorations.Content?.Overlay);
                var title = Assert.Single(overlay.GetVisualDescendants().OfType<Panel>(), panel => panel.Name == "PART_TitleTextPanel");
                Assert.Equal(0, title.Opacity);
                Assert.Contains(overlay.GetVisualDescendants().OfType<Button>(), button => button.Name == "PART_CloseButton" && button.IsVisible);
            }
        }
        if (OperatingSystem.IsMacOS() && RuntimeInformation.ProcessArchitecture == Architecture.Arm64 &&
            window.TryGetPlatformHandle() is { HandleDescriptor: "NSWindow", Handle: not 0 } handle &&
            !MacCaption.FullScreen(handle.Handle))
        {
            var lights = MacCaption.Measure(handle.Handle);
            var center = origin.Y + text.Bounds.Height / 2;
            Console.WriteLine($"{window.GetType().Name} · AppKit {lights} · content x={point.X}, center={center}");
            Assert.True(lights.Width > 0);
            Assert.True(point.X >= lights.Right);
            Assert.InRange(Math.Abs(lights.Center.Y - center), 0, 1);
        }
    }
}
