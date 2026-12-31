using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Scripting;

public sealed record EditorTimingChange(Guid ClipId, TextCue[] Timing);
