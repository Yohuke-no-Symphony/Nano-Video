using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia;

namespace VisualMusic.Desktop.Workbench;

[SupportedOSPlatform("macos")]
internal static class MacCaption
{
    private const string OBJC = "/usr/lib/libobjc.A.dylib";
    private const int FULL_SCREEN = 1 << 14;
    private const int UNIFIED_COMPACT = 4;

    internal static bool FullScreen(nint window) => (Send(window, Selector("styleMask")) & FULL_SCREEN) != 0;

    internal static nint InstallToolbar(nint window, nint previous)
    {
        var existing = Send(window, Selector("toolbar"));
        if (existing != 0)
        {
            return existing == previous ? previous : 0;
        }
        var toolbar = Send(Class("NSToolbar"), Selector("new"));
        if (toolbar != 0)
        {
            Set(window, Selector("setToolbar:"), toolbar);
            Set(window, Selector("setToolbarStyle:"), UNIFIED_COMPACT);
            Set(window, Selector("setTitlebarSeparatorStyle:"), 1);
            Set(toolbar, Selector("release"));
        }
        return toolbar;
    }

    internal static void RemoveToolbar(nint window, nint toolbar)
    {
        if (toolbar != 0 && Send(window, Selector("toolbar")) == toolbar)
        {
            Set(window, Selector("setToolbar:"), 0);
        }
    }

    internal static Rect Measure(nint window)
    {
        var view = Send(window, Selector("contentView"));
        if (view == 0)
        {
            return default;
        }
        var frame = Bounds(view, Selector("bounds"));
        var flipped = Send(view, Selector("isFlipped")) != 0;
        Rect result = default;
        for (var i = 0; i < 3; i++)
        {
            var button = Button(window, Selector("standardWindowButton:"), i);
            if (button == 0 || Send(button, Selector("window")) != window ||
                Send(button, Selector("isHiddenOrHasHiddenAncestor")) != 0)
            {
                continue;
            }
            var native = Convert(button, Selector("convertRect:toView:"), Bounds(button, Selector("bounds")), view);
            var y = flipped ? native.Y - frame.Y : frame.Bottom - native.Bottom;
            var rect = new Rect(native.X - frame.X, y, native.Width, native.Height);
            if (native.Width > 0 && native.Height > 0 && double.IsFinite(rect.Right) && double.IsFinite(rect.Bottom))
            {
                result = result.Width > 0 ? result.Union(rect) : rect;
            }
        }
        return result;
    }

    [DllImport(OBJC, EntryPoint = "sel_registerName")]
    private static extern nint Selector(string name);

    [DllImport(OBJC, EntryPoint = "objc_lookUpClass")]
    private static extern nint Class(string name);

    [DllImport(OBJC, EntryPoint = "objc_msgSend")]
    private static extern nint Send(nint target, nint selector);

    [DllImport(OBJC, EntryPoint = "objc_msgSend")]
    private static extern nint Button(nint window, nint selector, nint index);

    [DllImport(OBJC, EntryPoint = "objc_msgSend")]
    private static extern void Set(nint target, nint selector);

    [DllImport(OBJC, EntryPoint = "objc_msgSend")]
    private static extern void Set(nint target, nint selector, nint value);

    // Apple Silicon: CGRect is a homogeneous aggregate of four doubles.
    [DllImport(OBJC, EntryPoint = "objc_msgSend")]
    private static extern Rect Bounds(nint view, nint selector);

    [DllImport(OBJC, EntryPoint = "objc_msgSend")]
    private static extern Rect Convert(nint view, nint selector, Rect bounds, nint target);
}
