using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;

namespace NanoVideo.Scripting;

internal sealed record ScriptRequest(string Source, FrameContext Frame, double Energy,
    IReadOnlyDictionary<string, double>? Inputs = null, IReadOnlyDictionary<string, float[]>? Series = null,
    ScriptArtifact? Artifact = null, Guid? ScriptId = null, long Revision = 0, string? LanguageId = null,
    IReadOnlyDictionary<string, Vector2>? Vectors = null, ComponentInputs? Component = null,
    EditorSnapshot? Editor = null, EditorSelection? Selection = null, SimulationBatch? Simulation = null);
