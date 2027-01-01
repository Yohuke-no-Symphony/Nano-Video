using System.Security.Cryptography;

namespace NanoVideo.Desktop.Extensions;

/// <summary>Keep a versioned copy alive while the desktop may still hold native handles.</summary>
internal sealed class ProjectNativeLibrary(string path, Guid id, string hash, Action<Guid, string> running)
{
    internal string Path { get; } = path;

    internal void MarkLoaded() => running(id, hash);

    internal static ProjectNativeLibrary Stage(string directory, string name, Guid id, byte[] image,
        Action<Guid, string> running)
    {
        if (name != System.IO.Path.GetFileName(name))
        {
            throw new InvalidDataException(name);
        }
        var digest = Convert.ToHexString(SHA256.HashData(image));
        var file = System.IO.Path.Combine(directory, name);
        File.WriteAllBytes(file, image);
        return new(file, id, digest, running);
    }
}
