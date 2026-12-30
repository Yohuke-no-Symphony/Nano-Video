namespace NanoVideo.Core.Projects;

/// <summary>Property address inside a composition instance. Effects use instance IDs and properties use stable keys.</summary>
public readonly record struct PropertyReference(Guid ObjectId, string Property);
