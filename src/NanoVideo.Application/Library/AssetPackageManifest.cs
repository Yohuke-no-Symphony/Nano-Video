using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Library;

public sealed record AssetPackageManifest(int Version, AssetPackageFile[] Files, AssetPackageReference[] External,
    NamedSubclip[] Subclips);
