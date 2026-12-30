using NanoVideo.Core.Projects;
using NanoVideo.Media;

namespace NanoVideo.Pipeline;

internal interface IExportSession : IFrameSession
{
    event Action<ScriptLog>? ScriptLogged;
    AudioMix Mix { get; }
    bool SupportsConcurrentFrames { get; }
}
