using NanoVideo.Core.Projects;
using NanoVideo.Core.Frames;
using SkiaSharp;

namespace NanoVideo.Pipeline;

/// <summary>Precise evaluation interface shared by preview and export. Drawing delegates remain valid until the session is disposed.</summary>
public interface IFrameSession : IDisposable
{
    SKSizeI Size { get; }
    VideoTime Duration { get; }
    Task<Action<SKCanvas>> EvaluateAsync(FrameContext frame, CancellationToken token);
}
