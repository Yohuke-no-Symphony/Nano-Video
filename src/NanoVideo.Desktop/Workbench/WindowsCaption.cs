using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia.Controls;
using Avalonia.Platform;

namespace NanoVideo.Desktop.Workbench;

[StructLayout(LayoutKind.Sequential)]
internal readonly struct WindowsCaption
{
    private const int DWMWA_CAPTION_BUTTON_BOUNDS = 5;
    private const double BUTTON_WIDTH = 46;

    private int Left { get; }
    private int Top { get; }
    private int Right { get; }
    private int Bottom { get; }

    [SupportedOSPlatform("windows")]
    internal static double Measure(Window window)
    {
        if (window.IsVisible && window.WindowState != WindowState.Minimized &&
            window.TryGetPlatformHandle() is { HandleDescriptor: "HWND", Handle: not 0 } handle &&
            DwmGetWindowAttribute(handle.Handle, DWMWA_CAPTION_BUTTON_BOUNDS, out var bounds, Marshal.SizeOf<WindowsCaption>()) == 0 &&
            bounds.Right > bounds.Left && bounds.Bottom > bounds.Top)
        {
            return (bounds.Right - bounds.Left) / window.RenderScaling;
        }

        var count = 1 + (window.CanMinimize ? 1 : 0) + (window.CanMaximize ? 1 : 0);
        return BUTTON_WIDTH * count;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint window, int attribute, out WindowsCaption bounds, int size);
}
