using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;

namespace NanoVideo.Scripting;

/// <summary>Static component description derived from script declarations. Reading it requires no project assembly load.</summary>
public sealed record ComponentSchema(Guid ScriptId, string TypeName, string MenuPath, string Path, ScriptPort[] Ports)
    : IComponentDeclaration
{
    internal ComponentMetadata? Metadata { get; init; }
    public string[] BaseTypes => Metadata?.BaseTypes ?? [];
    public string? MultiplicityGroup => Metadata?.MultiplicityGroup;
    public bool DisallowMultiple => MultiplicityGroup is not null;
    public string[] RequiredTypes => Metadata?.RequiredTypes ?? [];
    public string? CustomEditorType => Metadata?.CustomEditorType;
    public InspectorButton[] Buttons => Metadata?.Buttons ?? [];
    public FrameRate? SimulationRate => Metadata?.SimulationRate;
    public bool IsStateful => SimulationRate is not null;
    public IEnumerable<ScriptPort> Inputs => Ports.Where(port => !port.IsOutput);
    public IEnumerable<ScriptPort> Outputs => Ports.Where(port => port.IsOutput);
    public IEnumerable<ScriptPort> InspectorInputs => Inputs.OrderBy(port => port.Order);
    public IEnumerable<ScriptPort> InspectorOutputs => Outputs.OrderBy(port => port.Order);

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<ScriptComponent, ScriptPort[]> expanded = new();

    public ScriptPort[] ExpandInputs(ScriptComponent component) => expanded.GetValue(component,
        current => ComponentValues.Expand(Inputs, current.Fields).ToArray());
}
