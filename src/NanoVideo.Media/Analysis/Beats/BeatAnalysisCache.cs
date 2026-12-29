using NanoVideo.Core.Projects;

namespace NanoVideo.Media;

internal sealed record BeatAnalysisCache(int Version, string SourceKey, long SampleCount, BeatAnalysisOptions Options,
    BeatMap Map);
