using System.Runtime.InteropServices;

namespace NanoVideo.Rendering;

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct ShaderTransferSample(long Uploaded, long Reused, long Readback,
    long UploadNanoseconds, long WaitNanoseconds);
