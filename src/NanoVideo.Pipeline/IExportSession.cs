using NanoVideo.Core.Projects;
using NanoVideo.Core.Frames;
using SkiaSharp;
using NanoVideo.Media;

namespace NanoVideo.Pipeline;

internal interface IExportSession : IFrameSession
{
    Task<Action<SKCanvas>> EvaluateExportAsync(FrameContext frame, bool transparent, CancellationToken token);
    Task DrawExportAsync(FrameContext frame, bool transparent, SKCanvas canvas, CancellationToken token,
        PreviewRender? timings = null);
    event Action<ScriptLog>? ScriptLogged;
    AudioMix Mix { get; }
    bool SupportsConcurrentFrames { get; }
    bool SupportsRecordedExport { get; }
}
