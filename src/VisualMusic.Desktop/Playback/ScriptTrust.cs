using VisualMusic.Application.Projects;
using VisualMusic.Core.Graph;
using VisualMusic.Core.Projects;
using VisualMusic.Graph;

namespace VisualMusic.Desktop.Playback;

internal sealed class ScriptTrust
{
    private HashSet<string> allowed = new(StringComparer.Ordinal);
    private string? project;
    private string? record;
    private bool trusted;

    internal static IEnumerable<string> Sources(NodeGraph? graph)
    {
        if (graph is null)
        {
            yield break;
        }
        foreach (var node in graph.Nodes)
        {
            if (node.Kind is "Code" or "Draw" ||
                node.Kind == "Shader" && node.Source != NodeCatalog.Create("Shader", 0, 0).Source)
            {
                yield return node.Source;
            }
        }
    }

    internal static IEnumerable<string> Sources(ProjectDocument document)
    {
        return document.Scripts.Where(s => s.Kind != "Shader" || s.Source != NodeCatalog.Create("Shader", 0, 0).Source)
            .Select(s => s.Source).Concat(document.Graphs.SelectMany(g => Sources(g.Graph)))
            .Concat(Sources(document.Graph)).Distinct();
    }

    public void Open(string directory, string path)
    {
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
        trusted = true;
    }

    public void Revoke()
    {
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

    public void Allow(NodeGraph? graph) => allowed = Sources(graph).ToHashSet(StringComparer.Ordinal);
    public bool Allows(NodeGraph? graph) => trusted || Sources(graph).All(allowed.Contains);
    public bool Allows(ProjectDocument document) => trusted || !Sources(document).Any();
    public bool IsTrusted => trusted;
}
