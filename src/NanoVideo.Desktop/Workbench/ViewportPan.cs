using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace NanoVideo.Desktop.Workbench;

internal static class ViewportPan
{
    private static readonly Cursor move = new(StandardCursorType.SizeAll);

    public static void AttachScroll(Control content)
    {
        Attach(content, _ =>
        {
            var scroll = content as ScrollViewer ?? content.FindAncestorOfType<ScrollViewer>();
            if (scroll is null)
            {
                return null;
            }
            var offset = scroll.Offset;
            return delta => scroll.Offset = offset - delta;
        });
    }

    // Capture before a port, handle or timeline item can begin an edit. Always measure from
    // the original press in window coordinates, even if scrolling moves the control itself.
    public static void Attach(Control view, Func<PointerPressedEventArgs, Action<Vector>?> begin)
    {
        IPointer? pointer = null;
        Action<Vector>? pan = null;
        Point origin = default;
        Cursor? previous = null;

        void Release()
        {
            if (pointer is null)
            {
                return;
            }
            var current = pointer;
            pointer = null;
            pan = null;
            view.SetCurrentValue(InputElement.CursorProperty, previous);
            if (current.Captured == view)
            {
                current.Capture(null);
            }
        }

        view.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
        {
            if (pointer is not null || !e.GetCurrentPoint(view).Properties.IsMiddleButtonPressed ||
                begin(e) is not { } update)
            {
                return;
            }
            e.Handled = true;
            if (view.Focusable)
            {
                view.Focus();
            }
            origin = e.GetPosition(null);
            pan = update;
            previous = view.Cursor;
            view.SetCurrentValue(InputElement.CursorProperty, move);
            pointer = e.Pointer;
            pointer.Capture(view);
        }, RoutingStrategies.Tunnel);
        view.AddHandler(InputElement.PointerMovedEvent, (_, e) =>
        {
            if (pointer == e.Pointer && pan is { } update)
            {
                update(e.GetPosition(null) - origin);
                e.Handled = true;
            }
        }, RoutingStrategies.Tunnel);
        view.AddHandler(InputElement.PointerReleasedEvent, (_, e) =>
        {
            if (pointer == e.Pointer)
            {
                Release();
                e.Handled = true;
            }
        }, RoutingStrategies.Tunnel);
        view.AddHandler(InputElement.PointerWheelChangedEvent, (_, e) =>
        {
            if (pointer is not null)
            {
                e.Handled = true;
            }
        }, RoutingStrategies.Tunnel);
        view.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (pointer is not null && e.Key == Key.Escape)
            {
                Release();
                e.Handled = true;
            }
        }, RoutingStrategies.Tunnel);
        view.PointerCaptureLost += (_, e) =>
        {
            if (pointer == e.Pointer && e.Source == view)
            {
                Release();
            }
        };
        view.DetachedFromVisualTree += (_, _) => Release();
        view.DataContextChanged += (_, _) => Release();
    }
}
