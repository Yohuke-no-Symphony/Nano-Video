using System.Runtime.InteropServices;

namespace NanoVideo.Application.Projects;

// DUPLICATE_EXTENTS_DATA from winioctl.h.
[StructLayout(LayoutKind.Sequential)]
internal readonly struct AssetCopyExtent(nint source, long offset, long length)
{
    private readonly nint sourceHandle = source;
    private readonly long sourceOffset = offset;
    private readonly long targetOffset = offset;
    private readonly long byteCount = length;
}
