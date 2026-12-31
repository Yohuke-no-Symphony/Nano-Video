namespace NanoVideo.Scripting;

internal sealed record ScriptAssemblyResult(ScriptCompileRequest Request, ScriptArtifact Artifact, bool Cached);
