using Microsoft.Win32.SafeHandles;

namespace NanoVideo.Media.Interop;

/// <summary>A complete top-left BGRA8 texture. The decoder may close before its last reader.</summary>
public sealed class NativeVideoTexture : SafeHandleZeroOrMinusOneIsInvalid
{
    internal NativeVideoTexture(nint texture) : base(true)
    {
        SetHandle(texture);
    }

    protected override bool ReleaseHandle()
    {
        NativeMethods.DecodeTextureRelease(handle);
        return true;
    }
}
