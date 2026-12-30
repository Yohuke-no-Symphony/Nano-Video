using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using NanoVideo.Desktop.Views;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

internal static class WindowHeaderAssertions
{
    internal static void Check(Window window)
    {
        window.UpdateLayout();
        Assert.True(window.ExtendClientAreaToDecorationsHint);
        Control caption;
        if (window is MainWindow main)
        {
            caption = main.MenuBar;
        }
        else
        {
            var header = Assert.Single(window.GetVisualDescendants().OfType<WindowHeader>());
            var text = header.FindControl<TextBlock>("Caption")!;
            Assert.Equal(window.Title ?? "", text.Text ?? "");
            caption = header.FindControl<Grid>("TitleBar")!;
        }
        var point = caption.TranslatePoint(default, window)!.Value;
        Assert.True(caption.Bounds.Width > 0 && caption.Bounds.Height > 0);
        if (OperatingSystem.IsMacOS() && RuntimeInformation.ProcessArchitecture == Architecture.Arm64 &&
            window.TryGetPlatformHandle() is { HandleDescriptor: "NSWindow", Handle: not 0 } handle &&
            !MacCaption.FullScreen(handle.Handle))
        {
            var lights = MacCaption.Measure(handle.Handle);
            var center = point.Y + caption.Bounds.Height / 2;
            Console.WriteLine($"{window.GetType().Name} · AppKit {lights} · content x={point.X}, center={center}");
            Assert.True(lights.Width > 0);
            Assert.True(point.X >= lights.Right);
            Assert.InRange(Math.Abs(lights.Center.Y - center), 0, 1);
        }
    }
}
