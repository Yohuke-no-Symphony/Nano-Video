namespace NanoVideo.Scripting;

/// <summary>Describes one keyed row in a project editor list. Omit Checked or Action to hide that control.</summary>
public sealed record EditorListRow(string Key, string Title, string? Detail = null, string? Icon = null,
    bool? Checked = null, string? Action = null);
