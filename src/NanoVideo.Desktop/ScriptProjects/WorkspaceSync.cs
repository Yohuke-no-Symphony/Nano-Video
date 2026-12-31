using System.Reflection;
using System.Text;
using System.Text.Json;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.ScriptProjects;

internal sealed class WorkspaceSync
{
    private readonly string project;
    private readonly string folder;
    private readonly string manifest;
    private readonly string? previousHash;
    private readonly Dictionary<string, ScriptBaseline> baseline;
    private readonly List<WorkspaceFile> pending = [];

    private readonly bool regenerate;

    internal WorkspaceSync(string project, bool direct = false, bool regenerate = false)
    {
        this.regenerate = regenerate;
        this.project = project;
        folder = Path.GetDirectoryName(project)!;
        manifest = Path.Combine(folder, direct
            ? $".{Path.GetFileName(project)}.sync.json" : ".nanovideo-sync.json");
        WorkspaceFile.RejectLink(folder);
        WorkspaceFile.RejectLink(Path.Combine(folder, "lib"));
        WorkspaceFile.RejectLink(project);
        if (WorkspaceFile.Read(manifest) is not { } data)
        {
            baseline = [];
            return;
        }
        previousHash = WorkspaceFile.Hash(data);
        try
        {
            baseline = JsonSerializer.Deserialize<Dictionary<string, ScriptBaseline>>(data)
                ?? throw new InvalidDataException(UiLanguage.Get("ScriptSyncEmpty"));
            if (!baseline.ContainsKey(Path.GetFileName(project)) ||
                !baseline.ContainsKey("lib/NanoVideo.Core.dll") ||
                !baseline.ContainsKey("lib/NanoVideo.Scripting.dll") ||
                baseline.Any(item => item.Value is null || !IsHash(item.Value.FileHash) ||
                    Path.GetExtension(item.Key) is ".cs" or ".hlsl" && !IsHash(item.Value.SourceHash)))
            {
                throw new InvalidDataException(UiLanguage.Format("ScriptSyncIncomplete", manifest));
            }
        }
        catch (JsonException error)
        {
            throw new InvalidDataException(UiLanguage.Format("ScriptSyncCorrupt", manifest), error);
        }
    }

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

    internal void AddReference(Assembly assembly)
    {
        var name = $"lib/{assembly.GetName().Name}.dll";
        Add(name, File.ReadAllBytes(assembly.Location), WorkspaceFile.Read(Path.Combine(folder, name)));
    }

    internal void AddSolution(string text)
    {
        var path = Path.ChangeExtension(project, ".sln");
        WorkspaceFile.RejectLink(path);
        Add(Path.GetFileName(path), Encoding.UTF8.GetBytes(text), WorkspaceFile.Read(path));
    }

    internal void AddProject(string text) =>
        Add(Path.GetFileName(project), Encoding.UTF8.GetBytes(text), WorkspaceFile.Read(project));

    internal void AddProject(string name, string text)
    {
        var path = Path.Combine(folder, name);
        var previous = WorkspaceFile.Read(path);
        if (regenerate && previous is not null && path != project)
        {
            File.Copy(path, path + $".{DateTime.UtcNow:yyyyMMddHHmmssfffffff}.bak");
        }
        Add(name, Encoding.UTF8.GetBytes(text), previous);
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
        Directory.CreateDirectory(Path.Combine(folder, "lib"));
        foreach (var item in pending)
        {
            WorkspaceFile.RejectLink(folder);
            item.Commit();
        }
    }

    private static IOException Conflict(string name, string path) =>
        new(UiLanguage.Format("ScriptSyncConflict", name, path));
}
