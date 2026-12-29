using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;

namespace NanoVideo.Scripting;

internal sealed record ScriptRequest(string Source, FrameContext Frame, double Energy,
    IReadOnlyDictionary<string, double>? Inputs = null, IReadOnlyDictionary<string, float[]>? Series = null,
    ScriptArtifact? Artifact = null, Guid? ScriptId = null, long Revision = 0, string? LanguageId = null,
    IReadOnlyDictionary<string, Vector2>? Vectors = null);
