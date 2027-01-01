using NanoVideo.Core.Projects;

namespace NanoVideo.Scripting;

internal sealed record ScriptCompileRequest(string Name, ScriptAsset[] Scripts, ScriptModule[] References,
    string Key, string Language, string Workspace, bool EditorOnly, bool OverlapEmission = false);
