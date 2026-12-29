using NanoVideo.Pipeline;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.Playback;

internal sealed class ScriptTrust
{
    private HashSet<string> allowed = new(StringComparer.Ordinal);
    private string? project;
    private string? record;
    private bool trusted;
    internal long Generation { get; private set; }

    public void Open(string directory, string path)
    {
        Generation++;
        record = Path.Combine(directory, "trusted-projects.json");
        project = Path.GetFullPath(path);
        allowed.Clear();
        trusted = Entries().Contains(project);
    }

    public void Grant(bool remember)
    {
        if (remember && project is not null && record is not null)
        {
            var entries = Entries();
            entries.Add(project);
            JsonFile.Write(record, entries);
        }
        Generation++;
        trusted = true;
    }

    public void Revoke()
    {
        Generation++;
        trusted = false;
        allowed.Clear();
        if (project is not null && record is not null)
        {
            var entries = Entries();
            if (entries.Remove(project))
            {
                JsonFile.Write(record, entries);
            }
        }
    }

    private HashSet<string> Entries()
    {
        try
        {
            return record is not null && File.Exists(record) ? JsonFile.Read<HashSet<string>>(record) : [];
        }
        catch (Exception error) when (error is IOException or System.Text.Json.JsonException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    public void Allow(NodeGraph? graph) => allowed = ScriptSources.Enumerate(graph).ToHashSet(StringComparer.Ordinal);
    public bool Allows(NodeGraph? graph) => trusted || ScriptSources.Enumerate(graph).All(allowed.Contains);
    public bool Allows(ProjectDocument document) => trusted || !ScriptSources.Enumerate(document).Any();
    public bool IsTrusted => trusted;
}
