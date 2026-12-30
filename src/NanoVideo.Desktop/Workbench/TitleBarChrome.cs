using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace NanoVideo.Desktop.Workbench;

internal sealed class TitleBarChrome
{
    internal const double MINIMUM_HEIGHT = 38;
    private readonly Window window;
    private readonly WindowHeaderLayout surface;
    private nint toolbar;
    private bool pending;
    private bool closed;

    public TitleBarChrome(Window window, WindowHeaderLayout surface)
    {
        this.window = window;
        window.ExtendClientAreaToDecorationsHint = true;
        this.surface = surface;
        window.Opened += Schedule;
        window.ScalingChanged += Schedule;
        window.PropertyChanged += Changed;
        window.Closed += Closed;
        Update();
    }

    private void Closed(object? sender, EventArgs e)
    {
        closed = true;
        window.Opened -= Schedule;
        window.ScalingChanged -= Schedule;
        window.PropertyChanged -= Changed;
        window.Closed -= Closed;
    }

    private void Changed(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Window.WindowStateProperty || e.Property == Window.WindowDecorationMarginProperty
            || e.Property == Window.CanMinimizeProperty || e.Property == Window.CanMaximizeProperty
            || e.Property == TopLevel.ClientSizeProperty || e.Property == Visual.IsVisibleProperty)
        {
            Schedule(sender, EventArgs.Empty);
        }
    }

    private void Schedule(object? sender, EventArgs e)
    {
        if (!pending && !closed)
        {
            pending = true;
            Dispatcher.UIThread.Post(Update, DispatcherPriority.Loaded);
        }
    }

    internal static (double Height, Thickness Insets) Align(Rect lights)
    {
        var span = lights.Center.Y * 2;
        var height = Math.Max(MINIMUM_HEIGHT, Math.Ceiling(span));
        return (height, new(Math.Max(0, lights.Right) + 10, 0, 12, height - span));
    }

    private void Update()
    {
        pending = false;
        if (closed)
        {
            return;
        }
        var full = window.WindowState == WindowState.FullScreen;
        var height = MINIMUM_HEIGHT;
        var insets = new Thickness(!full && OperatingSystem.IsMacOS() ? 92 : 12, 0, 12, 0);
        if (!full && OperatingSystem.IsWindows())
        {
            var buttons = WindowsCaption.Measure(window);
            insets = new(12, 0, Math.Max(buttons + 10, window.WindowDecorationMargin.Right), 0);
        }
        if (OperatingSystem.IsMacOS() && RuntimeInformation.ProcessArchitecture == Architecture.Arm64
            && window.TryGetPlatformHandle() is { HandleDescriptor: "NSWindow", Handle: not 0 } handle)
        {
            var native = handle.Handle;
            if (MacCaption.FullScreen(native))
            {
                MacCaption.RemoveToolbar(native, toolbar);
                toolbar = 0;
                insets = new(12, 0);
            }
            else if (!full)
            {
                toolbar = MacCaption.InstallToolbar(native, toolbar);
                var lights = MacCaption.Measure(native);
                if (lights.Width > 0 && lights.Center.Y > 0)
                {
                    (height, insets) = Align(lights);
                }
            }
        }
        surface.Margin = insets;
        surface.RowDefinitions[0].Height = new GridLength(height - insets.Bottom);
        window.ExtendClientAreaTitleBarHeightHint = height;
    }
}
