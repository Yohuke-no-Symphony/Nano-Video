namespace NanoVideo.Export.Worker;

internal readonly record struct FileVersion(long Length, DateTime LastWrite, DateTime Created)
{
    internal static FileVersion? Capture(string path)
    {
        var file = new FileInfo(path);
        return file.Exists ? new(file.Length, file.LastWriteTimeUtc, file.CreationTimeUtc) : null;
    }
}
