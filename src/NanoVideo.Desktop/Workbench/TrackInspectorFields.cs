namespace NanoVideo.Desktop.Workbench;

internal sealed record TrackInspectorFields(InspectorValue Name, InspectorToggle Locked, InspectorToggle Visible,
    InspectorToggle Muted, InspectorToggle Solo);
