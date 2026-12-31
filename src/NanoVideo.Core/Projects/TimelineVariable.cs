using System.Text.Json.Serialization;

namespace NanoVideo.Core.Projects;

public sealed record TimelineVariable(Guid Id, string Name, BlackboardKind Kind, BlackboardValue DefaultValue)
{
    public bool IsPublic { get; init; } = true;
    public AssetKind? AssetKind { get; init; }
    public string[] Choices { get; init; } = [];

    [JsonIgnore]
    public bool Numeric => Kind is BlackboardKind.Number or BlackboardKind.Vector2 or BlackboardKind.Vector3 or BlackboardKind.Vector4;

    public bool Accepts(BlackboardValue value)
    {
        if (Kind == BlackboardKind.String)
        {
            return value.Text is not null && value.Value is null && value.AssetId is null;
        }
        if (Kind is BlackboardKind.Asset or BlackboardKind.Font)
        {
            return value.AssetId != Guid.Empty && value.Value is null && value.Text is null;
        }
        if (value.AssetId.HasValue || value.Text is not null || value.Value is not { IsValid: true } number)
        {
            return false;
        }
        return Kind switch
        {
            BlackboardKind.Vector2 => number.Count == 2,
            BlackboardKind.Vector3 => number.Count == 3,
            BlackboardKind.Vector4 => number.Count == 4,
            BlackboardKind.Number => number.Count == 1,
            BlackboardKind.Color => number.Count == 1 && number.X == (uint)number.X,
            BlackboardKind.Boolean => number.Count == 1 && number.X is 0 or 1,
            BlackboardKind.Enum => number.Count == 1 && number.X == Math.Truncate(number.X) &&
                number.X >= 0 && number.X < Choices.Length,
            _ => false
        };
    }
}
