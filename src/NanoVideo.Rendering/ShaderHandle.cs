using Microsoft.Win32.SafeHandles;

namespace NanoVideo.Rendering;

internal sealed class ShaderHandle() : SafeHandleZeroOrMinusOneIsInvalid(true)
{
    protected override bool ReleaseHandle()
    {
        ShaderNative.Destroy(handle);
        return true;
    }
}
