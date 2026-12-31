namespace NanoVideo.Core.Assets;

/// <summary>Supplies the persistent key of a field without taking a dependency on the script compiler.</summary>
public interface IDataAssetField
{
    string Id { get; }
}
