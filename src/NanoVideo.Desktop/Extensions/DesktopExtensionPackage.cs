using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia.Controls;

namespace NanoVideo.Desktop.Extensions;

// Authorize the bytes that are subsequently loaded. Never resolve files from a project or a package-specified search path.
internal sealed record DesktopExtensionPackage(DesktopExtensionManifest Manifest, string Digest,
    Dictionary<string, byte[]> Files)
{
    internal const string MANIFEST = "extension.json";
    internal const int API_VERSION = 1;

    internal static string AvaloniaVersion => typeof(Control).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];

    internal static DesktopExtensionPackage Read(string path)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        if (path != Path.Combine(directory, MANIFEST) || new DirectoryInfo(directory).LinkTarget is not null ||
            new FileInfo(path).LinkTarget is not null)
        {
            throw new InvalidDataException(path);
        }
        var source = File.ReadAllBytes(path);
        var manifest = JsonSerializer.Deserialize<DesktopExtensionManifest>(source) ?? throw new InvalidDataException(path);
        if (!ValidId(manifest.Id) || manifest.ApiVersion != API_VERSION || string.IsNullOrWhiteSpace(manifest.EntryType) ||
            !Version.TryParse(manifest.Version, out _) || manifest.AvaloniaVersion != AvaloniaVersion)
        {
            throw new InvalidDataException($"{path} · API {API_VERSION} · Avalonia {AvaloniaVersion}");
        }
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase) { [MANIFEST] = source };
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(SHA256.HashData(source));
        foreach (var name in (manifest.Dependencies ?? []).Prepend(manifest.Assembly))
        {
            if (!ValidId(name) || !name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || files.ContainsKey(name))
            {
                throw new InvalidDataException(name);
            }
            var file = Path.Combine(directory, name);
            if (new FileInfo(file).LinkTarget is not null)
            {
                throw new InvalidDataException(file);
            }
            files.Add(name, File.ReadAllBytes(file));
            hash.AppendData(SHA256.HashData(files[name]));
        }
        return new(manifest, Convert.ToHexString(hash.GetHashAndReset()), files);
    }

    internal static bool ValidId(string? id) => !string.IsNullOrEmpty(id) &&
        Regex.IsMatch(id, @"\A[A-Za-z0-9][A-Za-z0-9._-]*\z", RegexOptions.NonBacktracking);
}
