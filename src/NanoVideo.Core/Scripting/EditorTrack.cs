using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Scripting;

public sealed record EditorTrack(Guid Id, string Name, TrackKind Kind, Guid? ParentId, bool Locked);
