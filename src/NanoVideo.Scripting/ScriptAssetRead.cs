using NanoVideo.Core.Assets;

namespace NanoVideo.Scripting;

internal sealed record ScriptAssetRead(long Revision, long Sequence, AssetReadRequest Request);
