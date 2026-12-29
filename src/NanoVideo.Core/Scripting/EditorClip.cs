using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Scripting;

public sealed record EditorClip(Guid Id, Guid TrackId, string Name, ClipKind Kind, double Start, double Duration, string? Text);
