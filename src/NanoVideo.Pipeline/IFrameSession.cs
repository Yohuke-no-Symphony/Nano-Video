using NanoVideo.Core.Frames;
using SkiaSharp;

namespace NanoVideo.Pipeline;

/// <summary>预览和导出共用的精确求值接口。绘制委托的有效期止于会话释放。</summary>
internal interface IFrameSession : IDisposable
{
    SKSizeI Size { get; }
    double Duration { get; }
    Task<Action<SKCanvas>> EvaluateAsync(FrameContext frame, CancellationToken token);
}
