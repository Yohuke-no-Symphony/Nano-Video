using System.Buffers;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using NanoVideo.Localization;

namespace NanoVideo.Application.Projects;

/// <summary>Creates an independent copy in the destination directory, verifies it and then publishes it. Returns whether cloning shared any data blocks.</summary>
public static class AssetCopy
{
    private const int AT_FDCWD = -2;
    private const uint CLONE_NOOWNERCOPY = 2;
    private const uint FSCTL_DUPLICATE_EXTENTS_TO_FILE = 0x00098344;
    private const int REFS_ALIGNMENT = 64 * 1024;
    private const long REFS_MAX_EXTENT = (1L << 32) - REFS_ALIGNMENT;

    public static bool Create(string source, string destination, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var temporary = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(destination))!, $".nv-copy-{Guid.NewGuid():N}.tmp");
        using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.SequentialScan);
        var length = input.Length;
        var modified = File.GetLastWriteTimeUtc(input.SafeFileHandle);
        var cloned = OperatingSystem.IsMacOS() && CloneFile(input.SafeFileHandle, AT_FDCWD, temporary, CLONE_NOOWNERCOPY) == 0;
        var created = cloned;
        try
        {
            if (!cloned)
            {
                using var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1);
                created = true;
                var offset = OperatingSystem.IsWindows() ? CloneExtents(input, output, length, token) : 0;
                cloned = offset > 0;
                if (offset < length)
                {
                    CopyRemaining(input, output, offset, length, token);
                }
                File.SetLastWriteTimeUtc(output.SafeFileHandle, modified);
            }
            token.ThrowIfCancellationRequested();
            var current = new FileInfo(source);
            if (current.Length != length || current.LastWriteTimeUtc != modified || new FileInfo(temporary).Length != length)
            {
                throw new IOException(LanguageCatalog.Format("ProjectFileExternalChanges", source));
            }
            File.Move(temporary, destination, overwrite: false);
            created = false;
            return cloned;
        }
        finally
        {
            if (created)
            {
                File.Delete(temporary);
            }
        }
    }

    private static void CopyRemaining(FileStream input, FileStream output, long offset, long length, CancellationToken token)
    {
        input.Position = output.Position = offset;
        var buffer = ArrayPool<byte>.Shared.Rent(128 * 1024);
        try
        {
            while (offset < length)
            {
                token.ThrowIfCancellationRequested();
                var size = (int)Math.Min(buffer.Length, length - offset);
                input.ReadExactly(buffer.AsSpan(0, size));
                output.Write(buffer, 0, size);
                offset += size;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    // Align both 4 KiB and 64 KiB ReFS clusters to 64 KiB. Let the OS check volume and integrity stream requirements.
    // Each request must be smaller than 4 GiB. Write any unaligned tail or range that cannot be cloned directly.
    private static long CloneExtents(FileStream input, FileStream output, long length, CancellationToken token)
    {
        var aligned = length - length % REFS_ALIGNMENT;
        if (aligned == 0)
        {
            return 0;
        }
        output.SetLength(aligned);
        long offset = 0;
        while (offset < aligned)
        {
            token.ThrowIfCancellationRequested();
            var size = Math.Min(REFS_MAX_EXTENT, aligned - offset);
            var range = new AssetCopyExtent(input.SafeFileHandle.DangerousGetHandle(), offset, size);
            if (DeviceIoControl(output.SafeFileHandle, FSCTL_DUPLICATE_EXTENTS_TO_FILE, in range,
                Marshal.SizeOf<AssetCopyExtent>(), 0, 0, out _, 0) == 0)
            {
                break;
            }
            offset += size;
        }
        return offset;
    }

    [DllImport("libSystem.B.dylib", EntryPoint = "fclonefileat")]
    private static extern int CloneFile(SafeFileHandle source, int directory,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string path, uint flags);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern int DeviceIoControl(SafeFileHandle file, uint code, in AssetCopyExtent input, int inputSize,
        nint output, int outputSize, out int bytesReturned, nint overlapped);
}
