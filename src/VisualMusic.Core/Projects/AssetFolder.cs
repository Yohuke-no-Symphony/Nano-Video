using System.Text.Json.Serialization;

namespace VisualMusic.Core.Projects;

public sealed record AssetFolder(Guid Id, Guid? ParentId, string Name)
{
    [JsonIgnore]
    public bool IsRoot => ParentId is null;
}
