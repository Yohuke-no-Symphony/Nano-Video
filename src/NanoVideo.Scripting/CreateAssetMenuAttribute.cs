namespace NanoVideo.Scripting;

/// <summary>Offers a DataAsset type in Assets/Create. Set Id when the type may move or be renamed.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class CreateAssetMenuAttribute(string? menuName = null) : Attribute, NanoVideo.Core.Assets.IDataAssetType
{
    public string? MenuName { get; set; } = menuName;
    public string? FileName { get; set; }
    public string? Icon { get; set; }
    public string? Id { get; set; }
    public int Order { get; set; }
}
