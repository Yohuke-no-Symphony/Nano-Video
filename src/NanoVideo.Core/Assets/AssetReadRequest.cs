namespace NanoVideo.Core.Assets;

/// <summary>只按本次目录内的 ID 请求内容。Count 表示本块最多返回的字节数。</summary>
public sealed record AssetReadRequest(Guid Id, AssetReadKind Kind = AssetReadKind.Bytes, long Offset = 0, int Count = 0);
