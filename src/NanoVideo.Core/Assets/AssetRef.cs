namespace NanoVideo.Core.Assets;

/// <summary>A resource ID that survives renames and moves. The current project or frozen catalog verifies the type during resolution.</summary>
public readonly record struct AssetRef<T>(Guid Id) where T : class
{
    public T? Load(AssetReader database) => database.LoadAsset<T>(Id);
}
