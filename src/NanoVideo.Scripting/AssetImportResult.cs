namespace NanoVideo.Scripting;

public sealed record AssetImportResult(ImportedObject[] Objects, Guid[] Dependencies);
