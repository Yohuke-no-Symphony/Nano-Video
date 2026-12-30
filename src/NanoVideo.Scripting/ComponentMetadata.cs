using NanoVideo.Core.Projects;

namespace NanoVideo.Scripting;

internal sealed record ComponentMetadata(string[] BaseTypes, string? MultiplicityGroup,
    string[] RequiredTypes, FrameRate? SimulationRate)
{
    public string? CustomEditorType { get; init; }
    public InspectorButton[] Buttons { get; init; } = [];
}
