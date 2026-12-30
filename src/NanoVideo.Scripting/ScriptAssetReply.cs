using NanoVideo.Core.Assets;

namespace NanoVideo.Scripting;

internal sealed record ScriptAssetReply(long Revision, long Sequence, AssetReadResult? Result, string? Error = null);
