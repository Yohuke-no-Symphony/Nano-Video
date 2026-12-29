using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Library;

public sealed record EffectPackageFile(Guid Id, string Path, string Kind, string Digest, ScriptAsset? Script = null);
