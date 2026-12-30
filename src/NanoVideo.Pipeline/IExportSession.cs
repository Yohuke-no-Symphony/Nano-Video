using NanoVideo.Core.Projects;
using NanoVideo.Core.Frames;
using SkiaSharp;
using NanoVideo.Media;

namespace NanoVideo.Pipeline;

internal interface IExportSession : IFrameSession
{
    Task<Action<SKCanvas>> EvaluateExportAsync(FrameContext frame, bool transparent, CancellationToken token);
    event Action<ScriptLog>? ScriptLogged;
    AudioMix Mix { get; }
    bool SupportsConcurrentFrames { get; }
}
