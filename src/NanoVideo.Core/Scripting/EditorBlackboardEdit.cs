using System.Text.Json.Serialization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Scripting;

/// <summary>A proposed edit to one timeline variable, target binding or public composition input.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record EditorBlackboardEdit(EditorBlackboardOperation Operation, Guid VariableId)
{
    public TimelineVariable? Variable { get; init; }
    public int? Index { get; init; }
    public CompositionAddress? Address { get; init; }
    public Guid? ClipId { get; init; }
    public BlackboardValue? Value { get; init; }

    internal bool Allowed()
    {
        if (VariableId == Guid.Empty || Index is < 0 || Index.HasValue && Operation != EditorBlackboardOperation.Update)
        {
            return false;
        }
        if (Operation is EditorBlackboardOperation.Add or EditorBlackboardOperation.Update)
        {
            return Variable is { Choices: not null, DefaultValue: not null } variable &&
                variable.Id == VariableId && Enum.IsDefined(variable.Kind) && !string.IsNullOrWhiteSpace(variable.Name) &&
                variable.Accepts(variable.DefaultValue) && Address is null && ClipId is null && Value is null;
        }
        if (Variable is not null)
        {
            return false;
        }
        if (Operation == EditorBlackboardOperation.SetInput)
        {
            return ClipId.HasValue && ClipId != Guid.Empty && Address is null &&
                Value?.AssetId != Guid.Empty && Value?.Value is not { IsValid: false };
        }
        if (ClipId.HasValue || Value is not null)
        {
            return false;
        }
        return Operation switch
        {
            EditorBlackboardOperation.Remove => Address is null,
            EditorBlackboardOperation.Bind or EditorBlackboardOperation.Unbind =>
                Address is { InstancePath: not null } && !Address.InstancePath.Contains(Guid.Empty) &&
                Address.Target.ObjectId != Guid.Empty && !string.IsNullOrWhiteSpace(Address.Target.Property),
            _ => false
        };
    }
}
