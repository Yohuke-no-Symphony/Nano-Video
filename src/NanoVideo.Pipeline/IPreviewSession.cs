using NanoVideo.Core.Frames;
using SkiaSharp;

namespace NanoVideo.Pipeline;

/// <summary>只有交互预览能选择代理帧和简化绘制。</summary>
internal interface IPreviewSession : IFrameSession
{
    Task<Action<SKCanvas>> EvaluatePreviewAsync(FrameContext frame, CancellationToken token, PreviewRender? request);
}
