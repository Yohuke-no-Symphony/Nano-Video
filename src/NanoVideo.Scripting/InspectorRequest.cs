using NanoVideo.Core.Scripting;

namespace NanoVideo.Scripting;

/// <summary>Instance snapshot for one inspector interaction. Field drawers can access only the subtree identified by Field.</summary>
public sealed record InspectorRequest(string Target, ComponentInputs Inputs, Dictionary<string, InspectorValue> Values)
{
    public string? Field { get; init; }
    public string? Action { get; init; }
    public InspectorRegistration? Registration { get; init; }
    public Guid? ButtonSource { get; init; }
}
