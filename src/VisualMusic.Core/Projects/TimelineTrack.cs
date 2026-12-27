namespace VisualMusic.Core.Projects;

public sealed record TimelineTrack(Guid AssetId, double OffsetSeconds, int[] MarchGroups, int[] SuiteGroups);
