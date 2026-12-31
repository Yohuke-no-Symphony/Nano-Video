using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.CodeAnalysis.CSharp;
using NanoVideo.Core.Projects;

namespace NanoVideo.Scripting;

// Snapshot exports use the owning project's cache. Standalone compilations have no project to write to.
internal sealed class ScriptCache
{
    private static readonly string[] artifactFiles = ["checksum", "analysis.json", "Project.dll", "Project.pdb"];
    private readonly string? projectDirectory;
    private readonly string? userCache;
    private readonly Lazy<byte[]>? signingKey;

    internal ScriptCache(string? projectDirectory)
    {
        this.projectDirectory = string.IsNullOrEmpty(projectDirectory) ? null : Path.GetFullPath(projectDirectory);
        var home = UserDataDirectory.Current;
        if (Path.IsPathFullyQualified(home))
        {
            userCache = Path.Combine(home, "ScriptCache");
            if (this.projectDirectory is not null)
            {
                signingKey = new(() => ReadSigningKey(userCache));
            }
        }
    }

    private string Resolve(string key, string name) => projectDirectory is null
        ? Path.Combine(userCache!, key, name)
        : ProjectCache.Resolve(projectDirectory, ProjectCache.SCRIPT_ASSEMBLIES, key, name);

    internal string? SymbolsPath(string key)
    {
        try
        {
            var path = userCache is null ? null : Resolve(key, "Project.pdb");
            return File.Exists(path) ? path : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }

    internal static string Key(ScriptAsset[] scripts, string[] sources, string name, ScriptModule[] references, bool editorOnly)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8);
        writer.Write(ScriptSdk.Version);
        writer.Write(name);
        writer.Write(editorOnly);
        writer.Write(references.Length);
        foreach (var module in references)
        {
            writer.Write(module.Name);
            writer.Write(module.Key);
        }
        foreach (var reference in ScriptLanguage.ReferenceAssemblies)
        {
            writer.Write(reference.ManifestModule.ModuleVersionId.ToByteArray());
        }
        writer.Write(typeof(NanoVideo.Compiler.ManagedCompiler).Module.ModuleVersionId.ToByteArray());
        writer.Write(typeof(CSharpCompilation).Module.ModuleVersionId.ToByteArray());
        writer.Write(typeof(object).Module.ModuleVersionId.ToByteArray());
        for (var i = 0; i < scripts.Length; i++)
        {
            var script = scripts[i];
            if (script.Kind == "Shader")
            {
                continue;
            }
            writer.Write(script.Id.ToByteArray());
            writer.Write(script.Kind);
            writer.Write(script.Path ?? $"{script.Label}.cs");
            writer.Write(script.Missing);
            writer.Write(sources[i]);
            writer.Write(script.Source == sources[i]);
        }
        return Convert.ToHexString(SHA256.HashData(stream.GetBuffer().AsSpan(0, (int)stream.Length)));
    }

    internal ScriptArtifact? Read(string key)
    {
        if (userCache is null)
        {
            return null;
        }
        try
        {
            var checksum = Resolve(key, "checksum");
            if (!File.Exists(checksum))
            {
                return null;
            }
            var metadata = File.ReadAllBytes(Resolve(key, "analysis.json"));
            var image = File.ReadAllBytes(Resolve(key, "Project.dll"));
            var symbols = File.ReadAllBytes(Resolve(key, "Project.pdb"));
            if (!CryptographicOperations.FixedTimeEquals(File.ReadAllBytes(checksum), Hash(metadata, image, symbols)))
            {
                return null;
            }
            var build = JsonSerializer.Deserialize<ScriptBuild>(metadata);
            return build?.Key == key ? new(build, image, symbols) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            return null;
        }
    }

    internal void Store(ScriptArtifact artifact)
    {
        if (userCache is null)
        {
            return;
        }
        try
        {
            var key = artifact.Build.Key;
            var metadata = JsonSerializer.SerializeToUtf8Bytes(artifact.Build);
            var checksum = Hash(metadata, artifact.Image, artifact.Symbols);
            var path = Resolve(key, "checksum");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            Write(Resolve(key, "Project.dll"), artifact.Image);
            Write(Resolve(key, "Project.pdb"), artifact.Symbols);
            Write(Resolve(key, "analysis.json"), metadata);
            Write(path, checksum);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            // Keep this compilation's in-memory output available when a cache location is unavailable.
        }
    }

    internal int Prune(IReadOnlySet<Guid> deleted, CancellationToken token)
    {
        if (projectDirectory is null || userCache is null)
        {
            return 0;
        }
        var count = 0;
        try
        {
            var root = ProjectCache.Resolve(projectDirectory, ProjectCache.SCRIPT_ASSEMBLIES);
            if (!Directory.Exists(root))
            {
                return 0;
            }
            foreach (var directory in Directory.EnumerateDirectories(root))
            {
                token.ThrowIfCancellationRequested();
                var key = Path.GetFileName(directory);
                if (key.Length != 64 || !key.All(char.IsAsciiHexDigit) ||
                    Read(key) is not { } artifact || !deleted.Overlaps(artifact.Build.Files.Keys))
                {
                    continue;
                }
                try
                {
                    // Leave unknown files and in-flight publications intact. Resolve each known file
                    // again before deleting it and never recurse into an untrusted directory.
                    if (Directory.EnumerateFileSystemEntries(directory).Any(path => !artifactFiles.Contains(Path.GetFileName(path))))
                    {
                        continue;
                    }
                    token.ThrowIfCancellationRequested();
                    foreach (var name in artifactFiles)
                    {
                        File.Delete(Resolve(key, name));
                    }
                    Directory.Delete(ProjectCache.Resolve(projectDirectory, ProjectCache.SCRIPT_ASSEMBLIES, key));
                    count++;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    // A busy or concurrently replaced cache entry can be rebuilt on demand.
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            // Cache maintenance cannot invalidate a completed source deletion.
        }
        return count;
    }

    private byte[] Hash(byte[] metadata, byte[] image, byte[] symbols)
    {
        // The project can supply both the DLL and its checksum. Authenticate the complete build,
        // including its input key in metadata, with a key that never travels with the project.
        using var hash = signingKey is null ? IncrementalHash.CreateHash(HashAlgorithmName.SHA256)
            : IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, signingKey.Value);
        hash.AppendData(SHA256.HashData(metadata));
        hash.AppendData(SHA256.HashData(image));
        hash.AppendData(SHA256.HashData(symbols));
        return hash.GetHashAndReset();
    }

    private static byte[] ReadSigningKey(string directory)
    {
        const int KEY_BYTES = 32;
        var path = Path.Combine(directory, "project.key");
        var file = new FileInfo(path);
        if (file.LinkTarget is not null || new DirectoryInfo(directory).LinkTarget is not null)
        {
            throw new InvalidDataException(path);
        }
        if (!file.Exists || file.Length != KEY_BYTES)
        {
            Directory.CreateDirectory(directory);
            try
            {
                Write(path, RandomNumberGenerator.GetBytes(KEY_BYTES), overwrite: file.Exists);
            }
            catch (IOException) when (File.Exists(path))
            {
                // Another compiler or export worker published the key first.
            }
        }
        var key = File.ReadAllBytes(path);
        return key.Length == KEY_BYTES ? key : throw new InvalidDataException(path);
    }

    private static void Write(string path, byte[] data, bool overwrite = true)
    {
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows())
            {
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            }
            using (var stream = new FileStream(temporary, options))
            {
                stream.Write(data);
            }
            File.Move(temporary, path, overwrite);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
