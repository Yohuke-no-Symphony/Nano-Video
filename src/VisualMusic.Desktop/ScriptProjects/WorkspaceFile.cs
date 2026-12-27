using System.Security.Cryptography;
using System.Text;

namespace VisualMusic.Desktop.ScriptProjects;

internal sealed record WorkspaceFile(string Path, byte[] Data, string? PreviousHash)
{
    private static readonly UTF8Encoding utf8 = new(false, true);

    internal static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data));
    internal static string Hash(string text) => Hash(utf8.GetBytes(text));

    internal static string Decode(byte[] data)
    {
        using var stream = new MemoryStream(data);
        using var reader = new StreamReader(stream, utf8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    internal static void RejectLink(string path)
    {
        var info = new FileInfo(path);
        if (info.LinkTarget is not null || info.Attributes != (FileAttributes)(-1) &&
            info.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            throw new IOException($"脚本工作区不允许使用符号链接或重解析点。{path}");
        }
    }

    internal static byte[]? Read(string path)
    {
        RejectLink(path);
        if (Directory.Exists(path))
        {
            throw new IOException($"文件位置已被目录占用。{path}");
        }
        return File.Exists(path) ? File.ReadAllBytes(path) : null;
    }

    internal void Commit()
    {
        var parent = System.IO.Path.GetDirectoryName(Path)!;
        RejectLink(parent);
        var temp = System.IO.Path.Combine(parent, $".{Guid.NewGuid():N}.tmp");
        var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (stream)
            {
                stream.Write(Data);
                stream.Flush(true);
            }
            RejectLink(parent);
            var current = Read(Path);
            if ((current is null ? null : Hash(current)) != PreviousHash)
            {
                throw new IOException($"写入前文件又有改动，已中止同步。{Path}");
            }
            File.Move(temp, Path, PreviousHash is not null);
        }
        finally
        {
            File.Delete(temp);
        }
    }
}
