using NanoVideo.Core.Assets;

namespace NanoVideo.Scripting;

public sealed record ImportedObject(string Key, string Name, bool IsMain, DataAssetDocument? Data,
    string? Extension, byte[]? Bytes);
