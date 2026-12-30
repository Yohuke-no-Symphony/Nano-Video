namespace NanoVideo.Scripting;

/// <summary>A field or action drawn by the host. Field references use declaration IDs independently of control display names.</summary>
public sealed record InspectorControl(string Key, string? Label = null, string? Group = null,
    bool ReadOnly = false, bool IsButton = false, string? HorizontalGroup = null);
