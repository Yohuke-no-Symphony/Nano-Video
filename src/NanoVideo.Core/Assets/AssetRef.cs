namespace NanoVideo.Core.Assets;

/// <summary>跨重命名、移动可保存的资源标识。解析时由当前工程或冻结目录核对类型。</summary>
public readonly record struct AssetRef<T>(Guid Id) where T : class
{
    public T? Load(AssetReader database) => database.LoadAsset<T>(Id);
}
