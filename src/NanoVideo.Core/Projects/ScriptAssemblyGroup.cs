namespace NanoVideo.Core.Projects;

public sealed record ScriptAssemblyGroup(string Name, bool EditorOnly, ScriptAsset[] Scripts,
    string[] References, ProjectResource[] Libraries)
{
    public Guid[] DefinitionIds { get; init; } = [];
}
