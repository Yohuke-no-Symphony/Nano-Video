using NanoVideo.Desktop.Timeline;

namespace NanoVideo.Desktop.Diagnostics;

internal sealed record ConsoleBookmark(Guid Timeline, TimelineSelection Selection, HashSet<Guid> Clips, double Position,
    Guid? Filter);
