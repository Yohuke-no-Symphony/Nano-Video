namespace NanoVideo.Core.Projects;

/// <summary>Identifies an editable member of a source file. Its resource GUID survives moves and renames.</summary>
public sealed record AssetMember(Guid ParentId, string Name);
