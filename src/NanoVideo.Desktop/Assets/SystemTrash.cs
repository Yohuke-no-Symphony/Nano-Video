using Microsoft.VisualBasic.FileIO;

namespace NanoVideo.Desktop.Assets;

internal static class SystemTrash
{
    public static void Send(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            if (Directory.Exists(path))
            {
                FileSystem.DeleteDirectory(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
            }
            else
            {
                FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
            }
            return;
        }
        var trash = OperatingSystem.IsMacOS()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".Trash")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local/share/Trash/files");
        Directory.CreateDirectory(trash);
        var dest = Path.Combine(trash, Path.GetFileName(path).TrimStart('.'));
        if (Path.Exists(dest))
        {
            dest = Path.Combine(trash, $"{Path.GetFileNameWithoutExtension(path)}-{Guid.NewGuid():N}{Path.GetExtension(path)}");
        }
        if (Directory.Exists(path))
        {
            Directory.Move(path, dest);
        }
        else
        {
            File.Move(path, dest);
        }
    }
}
