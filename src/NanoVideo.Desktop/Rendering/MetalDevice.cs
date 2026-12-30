using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;

namespace NanoVideo.Desktop.Rendering;

// Avalonia's public lease hides the device ID. Texture sharing requires a single Metal device.
internal sealed class MetalDevice : SafeHandleZeroOrMinusOneIsInvalid
{
    private const string CORE = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    internal MetalDevice() : base(true)
    {
        SetHandle(MTLCopyAllDevices());
        if (!IsInvalid && CFArrayGetCount(handle) == 1)
        {
            Device = CFArrayGetValueAtIndex(handle, 0);
        }
    }

    internal nint Device { get; }

    protected override bool ReleaseHandle()
    {
        CFRelease(handle);
        return true;
    }

    [DllImport("/System/Library/Frameworks/Metal.framework/Metal")]
    private static extern nint MTLCopyAllDevices();
    [DllImport(CORE)]
    private static extern nint CFArrayGetCount(nint array);
    [DllImport(CORE)]
    private static extern nint CFArrayGetValueAtIndex(nint array, nint index);
    [DllImport(CORE)]
    private static extern void CFRelease(nint handle);
}
