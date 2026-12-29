using NanoVideo.Application.Projects;

namespace NanoVideo.Desktop.Assets;

internal sealed record AssetHistoryEntry(ProjectChange Change, string Action, ImportedFiles? Files)
{
    public ImportedFiles? Files { get; private set; } = Files;
    public Guid Id { get; } = Guid.NewGuid();
    public Dictionary<Guid, ProjectHistory> AlternateHistories { get; } = [];
    public string[] RetainedVersions { get; init; } = [];

    public void RecordFirstSave(ProjectFile file)
    {
        if (!Change.Structural || Files != null || Change.Before.Graphs == Change.After.Graphs)
        {
            return;
        }
        var created = Change.After.Graphs.Where(graph => Change.Before.Graphs.All(old => old.Id != graph.Id)).ToArray();
        if (created.Length == 0 || created.Any(graph => !file.Document.GraphFiles.Any(reference =>
            reference.Id == graph.Id && reference.Path == graph.Path)))
        {
            return;
        }
        var paths = created.Select(graph => AssetDisk.Resolve(file.DirectoryPath, graph.Path)).ToArray();
        if (paths.All(path => File.Exists(path) && File.Exists(path + ".meta")))
        {
            Files = new(file, paths, [], generatedDocuments: true);
        }
    }
}
