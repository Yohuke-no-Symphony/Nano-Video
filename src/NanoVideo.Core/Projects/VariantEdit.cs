namespace NanoVideo.Core.Projects;

/// <summary>Preserves local changes for recovery or rebinding when accepting a source deletion or type replacement.</summary>
public sealed record VariantEdit(Guid Id, string Path, Guid? ObjectId, string BaseVersion, string Original, string Local);
