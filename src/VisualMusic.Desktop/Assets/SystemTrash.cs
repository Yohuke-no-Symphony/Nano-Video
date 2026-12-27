using Microsoft.VisualBasic.FileIO;

namespace VisualMusic.Desktop.Assets;

internal static class SystemTrash
{
    public static void Send(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
            return;
        }
        var trash = OperatingSystem.IsMacOS()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".Trash")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local/share/Trash/files");
        Directory.CreateDirectory(trash);
        var dest = Path.Combine(trash, Path.GetFileName(path));
        if (Path.Exists(dest))
        {
            dest = Path.Combine(trash, $"{Path.GetFileNameWithoutExtension(path)}-{Guid.NewGuid():N}{Path.GetExtension(path)}");
        }
        File.Move(path, dest);
    }
}
