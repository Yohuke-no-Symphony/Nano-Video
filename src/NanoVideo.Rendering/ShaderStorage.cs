using Microsoft.Win32.SafeHandles;

namespace NanoVideo.Rendering;

internal sealed class ShaderStorage() : SafeHandleZeroOrMinusOneIsInvalid(true)
{
    public static ShaderStorage Create(ShaderStorage? copy = null)
    {
        var result = copy is null ? ShaderNative.CreateHistory() : ShaderNative.CloneHistory(copy);
        if (result.IsInvalid)
        {
            throw new OutOfMemoryException();
        }
        return result;
    }

    protected override bool ReleaseHandle()
    {
        ShaderNative.DestroyHistory(handle);
        return true;
    }
}
