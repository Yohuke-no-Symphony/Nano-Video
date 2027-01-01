using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace NanoVideo.Desktop.Ui.Tests;

// Keep the automated, non-activating window on foreground timers without preventing display or system sleep.
[SupportedOSPlatform("macos")]
internal sealed class PlaybackProbeActivity : IDisposable
{
    private const string OBJC = "/usr/lib/libobjc.A.dylib";
    private const ulong USER_INITIATED_ALLOWING_IDLE_SLEEP = 0x00FFFFFFUL & ~(1UL << 20);
    private const ulong LATENCY_CRITICAL = 0xFF00000000UL;
    private readonly nint process;
    private readonly nint activity;

    internal PlaybackProbeActivity(bool interactive)
    {
        var pool = objc_autoreleasePoolPush();
        try
        {
            process = Send(objc_lookUpClass("NSProcessInfo"), sel_registerName("processInfo"));
            var reason = String(objc_lookUpClass("NSString"), sel_registerName("stringWithUTF8String:"), "NanoVideo playback measurements");
            var options = USER_INITIATED_ALLOWING_IDLE_SLEEP | (interactive ? LATENCY_CRITICAL : 0);
            activity = objc_retain(Begin(process, sel_registerName("beginActivityWithOptions:reason:"), options, reason));
        }
        finally
        {
            objc_autoreleasePoolPop(pool);
        }
    }

    public void Dispose()
    {
        End(process, sel_registerName("endActivity:"), activity);
        objc_release(activity);
    }

    [DllImport(OBJC)]
    private static extern nint objc_lookUpClass(string name);
    [DllImport(OBJC)]
    private static extern nint sel_registerName(string name);
    [DllImport(OBJC)]
    private static extern nint objc_autoreleasePoolPush();
    [DllImport(OBJC)]
    private static extern void objc_autoreleasePoolPop(nint pool);
    [DllImport(OBJC)]
    private static extern nint objc_retain(nint value);
    [DllImport(OBJC)]
    private static extern void objc_release(nint value);
    [DllImport(OBJC, EntryPoint = "objc_msgSend")]
    private static extern nint Send(nint instance, nint selector);
    [DllImport(OBJC, EntryPoint = "objc_msgSend")]
    private static extern nint String(nint instance, nint selector, string text);
    [DllImport(OBJC, EntryPoint = "objc_msgSend")]
    private static extern nint Begin(nint instance, nint selector, ulong options, nint reason);
    [DllImport(OBJC, EntryPoint = "objc_msgSend")]
    private static extern void End(nint instance, nint selector, nint activity);
}
