using VisualMusic.Core.Frames;
using VisualMusic.Core.Projects;

namespace VisualMusic.Scripting;

internal sealed record ScriptRequest(string Source, FrameContext Frame, double Energy,
    IReadOnlyDictionary<string, double>? Inputs = null, IReadOnlyDictionary<string, float[]>? Series = null,
    ScriptAsset[]? Scripts = null, Guid? ScriptId = null, long Revision = 0);
