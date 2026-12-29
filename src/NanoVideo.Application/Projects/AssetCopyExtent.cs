using System.Runtime.InteropServices;

namespace NanoVideo.Application.Projects;

// winioctl.h 的 DUPLICATE_EXTENTS_DATA。
[StructLayout(LayoutKind.Sequential)]
internal readonly struct AssetCopyExtent(nint source, long offset, long length)
{
    private readonly nint sourceHandle = source;
    private readonly long sourceOffset = offset;
    private readonly long targetOffset = offset;
    private readonly long byteCount = length;
}
