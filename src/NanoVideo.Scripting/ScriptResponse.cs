using NanoVideo.Core.Projects;

namespace NanoVideo.Scripting;

internal sealed record ScriptResponse(ScriptResult? Result = null, ScriptLog? Log = null);
