using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Scripting;

public sealed record EditorAsset(Guid Id, string Name, AssetKind Kind);
