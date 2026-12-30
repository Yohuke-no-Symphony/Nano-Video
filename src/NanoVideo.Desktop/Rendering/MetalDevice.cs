using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;

namespace NanoVideo.Desktop.Rendering;

// Avalonia 的公共租约不暴露设备标识。只有唯一的 Metal 设备可以安全地与工作台共享纹理。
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
