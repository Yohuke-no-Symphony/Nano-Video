namespace NanoVideo.Core.Assets;

/// <summary>Optional stable key for a type that may move between assemblies or namespaces.</summary>
public interface IDataAssetType
{
    string? Id { get; }
}
