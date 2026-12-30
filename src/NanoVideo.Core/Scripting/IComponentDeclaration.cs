namespace NanoVideo.Core.Scripting;

/// <summary>Static type information for edit commands to validate dependencies and exclusions without running project code.</summary>
public interface IComponentDeclaration
{
    Guid ScriptId { get; }
    string TypeName { get; }
    string[] BaseTypes { get; }
    string? MultiplicityGroup { get; }
    string[] RequiredTypes { get; }
}
