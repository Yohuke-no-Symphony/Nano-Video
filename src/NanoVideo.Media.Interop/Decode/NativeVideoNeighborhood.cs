using Microsoft.Win32.SafeHandles;

namespace NanoVideo.Media.Interop;

/// <summary>Bounded native source frames shared by decoders in a preview session.</summary>
public sealed class NativeVideoNeighborhood : SafeHandleZeroOrMinusOneIsInvalid
{
    public NativeVideoNeighborhood(long budget) : base(true)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(budget);
        MediaRuntime.EnsureLoaded();
        if (budget > 0 && NativeMethods.HasDecodeNeighbors)
        {
            SetHandle(NativeMethods.DecodeNeighborsCreate((ulong)budget));
        }
    }

    public (long Bytes, long Stored, long Hits) Usage
    {
        get
        {
            if (IsInvalid || IsClosed)
            {
                return default;
            }
            NativeMethods.DecodeNeighborsUsage(this, out var bytes, out var stored, out var hits);
            return (bytes, stored, hits);
        }
    }

    protected override bool ReleaseHandle()
    {
        NativeMethods.DecodeNeighborsDestroy(handle);
        return true;
    }
}
