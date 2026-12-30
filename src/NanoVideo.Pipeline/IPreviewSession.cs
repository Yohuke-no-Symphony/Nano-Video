using NanoVideo.Core.Frames;
using SkiaSharp;

namespace NanoVideo.Pipeline;

/// <summary>Only interactive preview can use proxy frames and simplified drawing.</summary>
internal interface IPreviewSession : IFrameSession
{
    Task<Action<SKCanvas>> EvaluatePreviewAsync(FrameContext frame, CancellationToken token, PreviewRender? request);
}
