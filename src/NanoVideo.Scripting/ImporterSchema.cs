namespace NanoVideo.Scripting;

/// <summary>Versioned, statically discovered importer settings and normalized file extensions.</summary>
public sealed record ImporterSchema(Guid ScriptId, string Id, string TypeName, int Version, string[] Extensions,
    ScriptPort[] Fields, bool Preprocess);
