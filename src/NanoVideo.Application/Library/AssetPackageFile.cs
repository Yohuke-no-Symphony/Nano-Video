using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Library;

public sealed record AssetPackageFile(Guid Id, string Path, string Kind, Guid[] Dependencies, bool IsRoot,
    long Length, string Digest, ScriptAsset? Script = null, ProjectAsset? Media = null,
    AssetOrigin? Origin = null, ImportProfile? ImportProfile = null, PluginImportSettings? Plugin = null);
