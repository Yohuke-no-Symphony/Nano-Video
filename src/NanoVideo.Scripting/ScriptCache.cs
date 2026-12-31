using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.CodeAnalysis.CSharp;
using NanoVideo.Core.Projects;

namespace NanoVideo.Scripting;

// Preview and export share host-generated artifacts from the current user cache. Declared libraries enter by content digest.
internal static class ScriptCache
{
    internal static string? DirectoryPath
    {
        get
        {
            var home = UserDataDirectory.Current;
            return Path.IsPathFullyQualified(home) ? Path.Combine(home, "ScriptCache") : null;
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

    internal static ScriptArtifact? Read(string key)
    {
        if (DirectoryPath is not { } root)
        {
            return null;
        }
        var directory = Path.Combine(root, key);
        try
        {
            if (!File.Exists(Path.Combine(directory, "checksum")))
            {
                return null;
            }
            var metadata = File.ReadAllBytes(Path.Combine(directory, "analysis.json"));
            var image = File.ReadAllBytes(Path.Combine(directory, "Project.dll"));
            var symbols = File.ReadAllBytes(Path.Combine(directory, "Project.pdb"));
            if (!File.ReadAllBytes(Path.Combine(directory, "checksum")).AsSpan().SequenceEqual(Hash(metadata, image, symbols)))
            {
                return null;
            }
            var build = JsonSerializer.Deserialize<ScriptBuild>(metadata);
            return build?.Key == key ? new(build, image, symbols) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    internal static void Store(ScriptArtifact artifact)
    {
        if (DirectoryPath is not { } root)
        {
            return;
        }
        try
        {
            var directory = Path.Combine(root, artifact.Build.Key);
            Directory.CreateDirectory(directory);
            var metadata = JsonSerializer.SerializeToUtf8Bytes(artifact.Build);
            Write(Path.Combine(directory, "Project.dll"), artifact.Image);
            Write(Path.Combine(directory, "Project.pdb"), artifact.Symbols);
            Write(Path.Combine(directory, "analysis.json"), metadata);
            Write(Path.Combine(directory, "checksum"), Hash(metadata, artifact.Image, artifact.Symbols));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Keep this compilation's in-memory output available when the user data directory is read-only.
        }
    }

    private static byte[] Hash(byte[] metadata, byte[] image, byte[] symbols)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(SHA256.HashData(metadata));
        hash.AppendData(SHA256.HashData(image));
        hash.AppendData(SHA256.HashData(symbols));
        return hash.GetHashAndReset();
    }

    private static void Write(string path, byte[] data)
    {
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllBytes(temporary, data);
            File.Move(temporary, path, true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
