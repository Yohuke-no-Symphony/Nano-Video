using VisualMusic.Core.Frames;

namespace VisualMusic.Scripting;

internal sealed record ScriptRequest(string Source, FrameContext Frame, double Energy,
    IReadOnlyDictionary<string, double>? Inputs = null, IReadOnlyDictionary<string, float[]>? Series = null);
