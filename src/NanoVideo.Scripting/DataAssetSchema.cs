namespace NanoVideo.Scripting;

/// <summary>Asset type metadata extracted without loading project code.</summary>
public sealed record DataAssetSchema(Guid ScriptId, string Id, string TypeName, string? MenuPath,
    string? FileName, string? Icon, int Order, ScriptPort[] Fields, string[] BaseTypes);
