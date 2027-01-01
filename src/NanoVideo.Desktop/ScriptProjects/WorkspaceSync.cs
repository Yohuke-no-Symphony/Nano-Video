using System.Reflection;
using System.Text;
using System.Text.Json;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.ScriptProjects;

internal sealed class WorkspaceSync
{
    internal const string CACHE_PATH = ProjectCache.FOLDER_NAME + "/" + ProjectCache.IDE;

    private readonly HashSet<string> sharedReferences = new(StringComparer.OrdinalIgnoreCase);
    private readonly string project;
    private readonly string folder;
    private readonly string manifest;
    private readonly string? previousHash;
    private readonly string? legacyManifest;
    private readonly string? legacyHash;
    private readonly Dictionary<string, string> legacyReferences = [];
    private readonly HashSet<string> projects = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ScriptBaseline> baseline;
    private readonly List<WorkspaceFile> pending = [];

    private readonly bool regenerate;

    internal WorkspaceSync(string project, bool direct = false, bool regenerate = false)
    {
        this.regenerate = regenerate;
        this.project = project;
        folder = Path.GetDirectoryName(project)!;
        WorkspaceFile.RejectLink(folder);
        WorkspaceFile.RejectLink(project);
        manifest = ProjectCache.Resolve(folder, ProjectCache.IDE, $"{Path.GetFileName(project)}.sync.json");
        var data = WorkspaceFile.Read(manifest);
        if (data is null)
        {
            var legacy = Path.Combine(folder, direct ? $".{Path.GetFileName(project)}.sync.json" : ".nanovideo-sync.json");
            data = WorkspaceFile.Read(legacy);
            if (data is null)
            {
                baseline = [];
                return;
            }
            legacyManifest = legacy;
            legacyHash = WorkspaceFile.Hash(data);
        }
        else
        {
            previousHash = WorkspaceFile.Hash(data);
        }
        try
        {
            baseline = JsonSerializer.Deserialize<Dictionary<string, ScriptBaseline>>(data)
                ?? throw new InvalidDataException(UiLanguage.Get("ScriptSyncEmpty"));
            if (!baseline.ContainsKey(Path.GetFileName(project)) ||
                !HasRuntimeReferences(baseline) ||
                baseline.Any(item => item.Value is null || !IsHash(item.Value.FileHash) ||
                    Path.GetExtension(item.Key) is ".cs" or ".hlsl" && !IsHash(item.Value.SourceHash)))
            {
                throw new InvalidDataException(UiLanguage.Format("ScriptSyncIncomplete", legacyManifest ?? manifest));
            }
        }
        catch (Exception error) when (direct && legacyManifest is null && error is JsonException or InvalidDataException)
        {
            // Direct projects can identify unmodified generated files without the cache. Snippet exports need their source baseline.
            baseline = [];
        }
        catch (JsonException error)
        {
            throw new InvalidDataException(UiLanguage.Format("ScriptSyncCorrupt", legacyManifest ?? manifest), error);
        }
    }

    // Snippet workspaces need their existing source hashes during the first export after an upgrade.
    private static bool HasRuntimeReferences(Dictionary<string, ScriptBaseline> entries) =>
        (entries.ContainsKey("lib/nv-core.dll") && entries.ContainsKey("lib/nv-scripting.dll")) ||
        (entries.ContainsKey("lib/NanoVideo.Core.dll") && entries.ContainsKey("lib/NanoVideo.Scripting.dll"));

    private static bool IsHash(string? value) => value is { Length: 64 } && value.All(char.IsAsciiHexDigit);

    internal ScriptAsset? ReadChange(string name, ScriptAsset script)
    {
        var path = Path.Combine(folder, name);
        var bytes = WorkspaceFile.Read(path);
        var last = baseline.GetValueOrDefault(name);
        if (bytes is null)
        {
            return last is null ? null : throw new FileNotFoundException(UiLanguage.Format("ScriptExternalMissing", script.Label), path);
        }
        if (last is null)
        {
            throw new IOException(UiLanguage.Format("ScriptSyncMissing", script.Label, path));
        }
        if (WorkspaceFile.Hash(bytes) == last.FileHash)
        {
            return null;
        }
        var external = ScriptSource.Decode(path, WorkspaceFile.Decode(bytes), script.Kind, script);
        if (external.Source == script.Source)
        {
            return null;
        }
        if (last.SourceHash != WorkspaceFile.Hash(script.Source))
        {
            throw Conflict(script.Label, path);
        }
        return external;
    }

    internal void AddSource(string name, ScriptAsset script)
    {
        var path = Path.Combine(folder, name);
        var current = WorkspaceFile.Read(path);
        var sourceHash = WorkspaceFile.Hash(script.Source);
        var last = baseline.GetValueOrDefault(name);
        if (current is not null && last is not null)
        {
            var hash = WorkspaceFile.Hash(current);
            if (hash != last.FileHash)
            {
                var external = ScriptSource.Decode(path, WorkspaceFile.Decode(current), script.Kind, script);
                if (external.Source != script.Source)
                {
                    throw last.SourceHash == sourceHash
                        ? new IOException(UiLanguage.Format("ScriptReadChanges", script.Label, path))
                        : Conflict(script.Label, path);
                }
                // Preserve synchronized files exactly, including headers and using directives reordered by an IDE.
                baseline[name] = new(hash, sourceHash);
                return;
            }
            if (last.SourceHash == sourceHash)
            {
                return;
            }
        }
        Add(name, Encoding.UTF8.GetBytes(ScriptSource.Encode(script)), current, sourceHash);
    }

    internal void AddReference(Assembly assembly) =>
        AddReference(assembly.GetName().Name!, File.ReadAllBytes(assembly.Location));

    internal static string ReferencePath(string assemblyName) => $"{CACHE_PATH}/{ProjectCache.LIB}/{assemblyName}.dll";

    internal void AddReference(string assemblyName, byte[] data)
    {
        // A worker view and a desktop UI project can share the same host reference.
        if (!sharedReferences.Add(assemblyName))
        {
            return;
        }
        var file = assemblyName + ".dll";
        var name = $"lib/{file}";
        if (legacyManifest is not null && baseline.TryGetValue(name, out var last))
        {
            legacyReferences[file] = last.FileHash;
        }
        var path = ProjectCache.Resolve(folder, ProjectCache.IDE, ProjectCache.LIB, file);
        var actual = WorkspaceFile.Read(path) is { } bytes ? WorkspaceFile.Hash(bytes) : null;
        var hash = WorkspaceFile.Hash(data);
        if (actual != hash)
        {
            pending.Add(new(path, data, actual));
        }
        baseline[name] = new(hash, null);
    }

    internal void AddSolution(string text)
    {
        var path = Path.ChangeExtension(project, ".sln");
        WorkspaceFile.RejectLink(path);
        AddGenerated(Path.GetFileName(path), text, WorkspaceFile.Read(path));
    }

    internal void AddProject(string name, string text)
    {
        var path = Path.Combine(folder, name);
        var previous = WorkspaceFile.Read(path);
        if (regenerate && previous is not null && path != project)
        {
            File.Copy(path, path + $".{DateTime.UtcNow:yyyyMMddHHmmssfffffff}.bak");
        }
        projects.Add(name);
        AddGenerated(name, text, previous);
    }

    // Clearing Caches may coincide with source additions or renames. Only replace an intact generated file.
    private void AddGenerated(string name, string text, byte[]? current)
    {
        var projectFile = Path.GetExtension(name) == ".csproj";
        string Signature(string hash) => projectFile ? $"\n<!-- NanoVideo {hash} -->" : $"\n# NanoVideo {hash}";
        if (current is not null && !baseline.ContainsKey(name))
        {
            var offset = Array.LastIndexOf(current, (byte)'\n');
            if (offset > 0 && current.AsSpan(offset).SequenceEqual(
                Encoding.UTF8.GetBytes(Signature(WorkspaceFile.Hash(current.AsSpan(0, offset))))))
            {
                baseline[name] = new(WorkspaceFile.Hash(current), null);
            }
        }
        Add(name, Encoding.UTF8.GetBytes(text + Signature(WorkspaceFile.Hash(text))), current);
    }

    private void Add(string name, byte[] data, byte[]? current, string? sourceHash = null)
    {
        var hash = WorkspaceFile.Hash(data);
        var actual = current is null ? null : WorkspaceFile.Hash(current);
        if (hash != actual)
        {
            var path = Path.Combine(folder, name);
            if (actual is not null && actual != baseline.GetValueOrDefault(name)?.FileHash &&
                !(regenerate && Path.GetExtension(name) is ".csproj" or ".sln"))
            {
                throw new IOException(UiLanguage.Format("ScriptExternalChange", path));
            }
            pending.Add(new(path, data, actual));
        }
        baseline[name] = new(hash, sourceHash);
    }

    internal void Commit()
    {
        // Validate all sources and references before recording sync state. Touch only listed paths and preserve old sources and IDE folders.
        var data = JsonSerializer.SerializeToUtf8Bytes(baseline);
        if (WorkspaceFile.Hash(data) != previousHash)
        {
            pending.Add(new(manifest, data, previousHash));
        }
        if (pending.Count == 0)
        {
            return;
        }
        WorkspaceFile.RejectLink(folder);
        Directory.CreateDirectory(ProjectCache.Resolve(folder, ProjectCache.IDE, ProjectCache.LIB));
        foreach (var item in pending)
        {
            WorkspaceFile.RejectLink(folder);
            _ = ProjectCache.Resolve(folder, ProjectCache.IDE, ProjectCache.LIB);
            item.Commit();
        }
        if (legacyManifest is not null && WorkspaceFile.Read(legacyManifest) is { } previous && WorkspaceFile.Hash(previous) == legacyHash)
        {
            File.Delete(legacyManifest);
            RemoveLegacyReferences();
        }
    }

    private void RemoveLegacyReferences()
    {
        var lib = Path.Combine(folder, "lib");
        if (legacyReferences.Count == 0 || !Directory.Exists(lib) || new DirectoryInfo(lib).LinkTarget is not null ||
            Directory.EnumerateFiles(folder).Any(path => path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
                && !projects.Contains(Path.GetFileName(path))))
        {
            return;
        }
        foreach (var (file, hash) in legacyReferences)
        {
            var path = Path.Combine(lib, file);
            if (new FileInfo(path).LinkTarget is null && WorkspaceFile.Read(path) is { } data && WorkspaceFile.Hash(data) == hash)
            {
                File.Delete(path);
            }
        }
        if (!Directory.EnumerateFileSystemEntries(lib).Any())
        {
            Directory.Delete(lib);
        }
    }

    private static IOException Conflict(string name, string path) =>
        new(UiLanguage.Format("ScriptSyncConflict", name, path));
}
